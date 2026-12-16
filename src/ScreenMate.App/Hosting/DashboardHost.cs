using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using ScreenMate.Core.Bridge;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Settings;
using ScreenMate.Plugins;

namespace ScreenMate.App.Hosting;

/// <summary>
/// 仪表盘宿主：配置 WebView2（虚拟主机映射 + 插件清单注入）、接线数据桥。
/// 虚拟主机：screenmate.local → 随包 web 目录；screenmate.user.local → 用户插件目录。
/// </summary>
public sealed class DashboardHost
{
    public const string BuiltInHost = "screenmate.local";
    public const string UserHost = "screenmate.user.local";
    public const string DataHost = "screenmate.data.local";

    /// <summary>固定列数的上限（与 layout-engine.js 的 autoColumns 上限一致；100 卡需要更密的自动网格）。</summary>
    public const int MaxColumns = 16;

    private readonly AppPaths _paths;
    private readonly Func<PluginLoader> _loaderFactory;
    private readonly Func<IEnumerable<PluginSource>> _sources;
    private readonly BridgeDispatcher _bridge;
    private readonly IAppLog _log;
    private readonly Dispatcher _dispatcher;
    private readonly bool _diagnostics;
    private CoreWebView2? _core;
    private Microsoft.Web.WebView2.Wpf.WebView2? _view;

    /// <summary>仪表盘加载完成（页面可用，宿主可以推事件了）。</summary>
    public event EventHandler? DashboardReady;

    /// <param name="diagnostics">
    /// 诊断模式：开启后执行页面自检、数据桥自检并允许 DevTools。
    /// 默认关闭——这些自检会拖慢启动、刷屏日志（docs/design/15 §P1-2）。
    /// </param>
    public DashboardHost(
        AppPaths paths,
        Func<PluginLoader> loaderFactory,
        BridgeDispatcher bridge,
        IAppLog log,
        Dispatcher dispatcher,
        Func<IEnumerable<PluginSource>>? sources = null,
        bool diagnostics = false)
    {
        _paths = paths;
        _loaderFactory = loaderFactory;
        _sources = sources ?? (() => Array.Empty<PluginSource>());
        _bridge = bridge;
        _log = log;
        _dispatcher = dispatcher;
        _diagnostics = diagnostics;
    }

    public async Task EnsureReadyAsync(
        Microsoft.Web.WebView2.Wpf.WebView2 view,
        int columns = 4,
        string? wallpaperFolder = null,
        int stress = 0)
    {
        if (_core is not null && ReferenceEquals(_core, view.CoreWebView2))
        {
            return;
        }

        await view.EnsureCoreWebView2Async();
        var core = view.CoreWebView2!;
        _core = core;
        _view = view;

        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = _diagnostics;
        core.Settings.IsStatusBarEnabled = false;

        Directory.CreateDirectory(_paths.WebRoot);
        Directory.CreateDirectory(_paths.UserPluginsRoot);

        core.SetVirtualHostNameToFolderMapping(
            BuiltInHost,
            _paths.WebRoot,
            CoreWebView2HostResourceAccessKind.DenyCors);
        // 用户插件主机改为 Allow Cors：页面要 fetch 插件源码文本（包一层后经 blob URL 执行）
        // 与 style.css 文本（注入 shadow root 的构造样式表）→ 跨源读取必需（docs/research/10 §2）。
        core.SetVirtualHostNameToFolderMapping(
            UserHost,
            _paths.UserPluginsRoot,
            CoreWebView2HostResourceAccessKind.Allow);

        // 宿主运行时数据（插件清单）：跨源读取，需要允许 CORS。
        core.SetVirtualHostNameToFolderMapping(
            DataHost,
            _paths.WebDataRoot,
            CoreWebView2HostResourceAccessKind.Allow);

        // 壁纸素材目录（可为空）；必须在导航前映射，否则页面首次取图会 404。
        if (!string.IsNullOrWhiteSpace(wallpaperFolder) && Directory.Exists(wallpaperFolder))
        {
            core.SetVirtualHostNameToFolderMapping(
                WallpaperHost.VirtualHost,
                wallpaperFolder,
                CoreWebView2HostResourceAccessKind.Allow);
        }

        var descriptors = _loaderFactory().Load(_sources());

        _log.Info($"已加载插件 {descriptors.Count} 个：{string.Join(", ", descriptors.Select(d => d.Id))}");
        WritePluginManifest(descriptors);

        core.WebMessageReceived += OnWebMessageReceived;

        // 导航守卫（2026-12-04）：顶层文档只许停在我们的虚拟主机上。
        //
        // 为什么必须：数据桥（WebMessageReceived）**不校验消息来源**，而 pluginId 由插件自报。
        // 只要顶层被导航到任意外部站点（插件一个 location.href=），
        // 那个页面就能自报内置插件 id 调 net.fetchSecret（用你的 Key 打白名单域名）、
        // settings.get 读别人插件的设置、tray.publish 伪造托盘内容。
        core.NavigationStarting += OnNavigationStarting;

        // 弹窗一律拦掉：副屏上凭空弹出浏览器窗口不是用户想要的行为（壁纸页里的链接点了就弹）。
        // 以后真要「用默认浏览器打开」，在这里改成 Process.Start 即可。
        core.NewWindowRequested += OnNewWindowRequested;
        core.NavigationCompleted += async (_, e) =>
        {
            _log.Info($"仪表盘导航完成：success={e.IsSuccess} error={e.WebErrorStatus} uri={core.Source}");
            if (!e.IsSuccess)
            {
                return;
            }

            if (!_diagnostics)
            {
                // 非诊断模式：不做自检（拖慢启动 + 刷屏日志），直接进入就绪状态。
                DashboardReady?.Invoke(this, EventArgs.Empty);
                return;
            }

            // 自检：页面里到底挂上了几个插件、时钟内容是否在渲染。
            try
            {
                // 插件清单是页面自己 fetch 的，等它落地再自检。
                await Task.Delay(800);
                var report = await core.ExecuteScriptAsync(SelfCheckScript);
                _log.Info($"仪表盘自检：{report}");

                var bridgeReport = await core.ExecuteScriptAsync(BridgeSelfCheckStart);
                await Task.Delay(600);
                bridgeReport = await core.ExecuteScriptAsync(BridgeSelfCheckRead);
                _log.Info($"数据桥自检：{bridgeReport}");
            }
            catch (Exception ex)
            {
                _log.Error("仪表盘自检失败。", ex);
            }

            DashboardReady?.Invoke(this, EventArgs.Empty);

            try
            {
                // 壁纸等宿主推送的内容在就绪后才到，再补一次自检。
                await Task.Delay(2500);
                var report = await core.ExecuteScriptAsync(SelfCheckScript);
                _log.Info($"仪表盘自检（延迟）：{report}");
            }
            catch (Exception ex)
            {
                _log.Error("仪表盘延迟自检失败。", ex);
            }
        };
        core.ProcessFailed += (_, e) => _log.Error($"WebView2 进程崩溃：{e.ProcessFailedKind} / {e.ExitCode}");

        core.Navigate(BuildUrl(columns, stress));
    }

    /// <summary>
    /// 写出插件清单（%APPDATA%\ScreenMate\web-data\plugins.json）。
    /// 页面自己 fetch 这个文件，插件启用/禁用变化后重写即可，无需重启 WebView2。
    /// </summary>
    public void WritePluginManifest(IReadOnlyList<PluginDescriptor> descriptors)
    {
        var json = JsonSerializer.Serialize(descriptors.Select(d => new
        {
            id = d.Id,
            name = d.Name,
            version = d.Version,
            @base = d.BaseUrl,
            entry = d.EntryUrl,
            style = d.StyleUrl,
            size = new { w = d.Width, h = d.Height },
            settings = d.Settings,

            // 卡片头由宿主渲染（图标 + 标题），插件只填内容（docs/design/40 §7）。
            description = d.Description,
            icon = d.Icon,
            iconGlyph = d.IconGlyph,

            // 规范元信息（docs/design/42）：插件页 / 插件市场分组与展示用。
            author = d.Author,
            homepage = d.Homepage,
            license = d.License,
            category = d.Category,
            tags = d.Tags,

            // 最小尺寸（CSS 像素；自由布局缩放不得小于它；null = 用默认下限）。
            minSize = d.MinWidth > 0 || d.MinHeight > 0 ? new { w = d.MinWidth, h = d.MinHeight } : null,

            // 品牌主题（颜色单一来源）：插件从 ctx.theme 读它，副屏与托盘用同一份颜色。
            theme = d.Theme is null
                ? null
                : new
                {
                    providers = d.Theme.ToDictionary(
                        p => p.Key,
                        p => new { name = p.Value.Name, accent = p.Value.Accent, accentTo = p.Value.AccentTo }),
                },
        }), new JsonSerializerOptions { WriteIndented = true });

        Directory.CreateDirectory(_paths.WebDataRoot);
        File.WriteAllText(Path.Combine(_paths.WebDataRoot, "plugins.json"), json);
    }

    /// <summary>
    /// 写出布局文件（%APPDATA%\ScreenMate\web-data\layout.json）。
    /// 页面自己 fetch 这个文件；用户拖拽后宿主重写，页面重新拉取即可生效。
    /// </summary>
    public void WriteLayout(string mode, IReadOnlyList<Core.Settings.LayoutItem> items)
    {
        var json = JsonSerializer.Serialize(new
        {
            mode = mode,
            items = items.Select(i => new
            {
                id = i.PluginId,
                x = i.X,
                y = i.Y,
                w = i.W,
                h = i.H,
            }),
        }, new JsonSerializerOptions { WriteIndented = true });

        Directory.CreateDirectory(_paths.WebDataRoot);
        File.WriteAllText(Path.Combine(_paths.WebDataRoot, "layout.json"), json);
    }

    /// <summary>顶层导航白名单：只允许我们自己的虚拟主机（外加 WebView2 的初始空白文档）。</summary>
    private static bool IsAllowedTopLevelUri(string? uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        // WebView2 控件的初始文档是 about:blank（不是远程源）。放行它，
        // 否则每次启动都会多两条「导航完成 success=False ConnectionAborted」的噪声日志，
        // 真正的导航失败反而被淹没。
        if (string.Equals(parsed.Scheme, "about", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return parsed.Host.Equals(BuiltInHost, StringComparison.OrdinalIgnoreCase)
            || parsed.Host.Equals(UserHost, StringComparison.OrdinalIgnoreCase)
            || parsed.Host.Equals(DataHost, StringComparison.OrdinalIgnoreCase)
            || parsed.Host.Equals(WallpaperHost.VirtualHost, StringComparison.OrdinalIgnoreCase);
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (IsAllowedTopLevelUri(e.Uri))
        {
            return;
        }

        e.Cancel = true;
        _log.Warn($"已拦截顶层导航到非虚拟主机：{e.Uri}（数据桥不校验来源，导航出去等于把桥交出去）。");
    }

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        _log.Info($"已拦截弹窗请求：{e.Uri}");
    }

    /// <summary>页面自检脚本：插件数量、时钟内容、壁纸背景、各内置插件的关键值。</summary>
    /// <remarks>插件内容在 Shadow DOM 里（docs/research/10）：用 __smDeep 穿透 shadow root 查。</remarks>
    private const string SelfCheckScript =
        "(function(){function deep(root,sel){var hit=root.querySelector(sel);if(hit)return hit;" +
        "var all=root.querySelectorAll('*');for(var i=0;i<all.length;i++){if(all[i].shadowRoot){var f=deep(all[i].shadowRoot,sel);if(f)return f;}}return null;}" +
        "function deepAll(root,sel){var out=Array.prototype.slice.call(root.querySelectorAll(sel));" +
        "var all=root.querySelectorAll('*');for(var i=0;i<all.length;i++){if(all[i].shadowRoot){out=out.concat(deepAll(all[i].shadowRoot,sel));}}return out;}" +
        "function text(sel){var n=deep(document,sel);return n?(n.textContent||''):'';}" +
        "return JSON.stringify({plugins: document.querySelectorAll('.plugin').length, " +
        "layout: (function(){var g=document.getElementById('grid');" +
        "var first=document.querySelector('.plugin');" +
        "return {mode: g ? g.className : '', editable: document.querySelectorAll('.plugin.sm-editable').length, " +
        "bar: !!document.querySelector('.sm-layout-bar'), " +
        "grid: !!document.querySelector('.sm-grid-overlay'), selected: document.querySelectorAll('.plugin.sm-selected').length, " +
        "first: first ? (Math.round(first.getBoundingClientRect().left) + ',' + Math.round(first.getBoundingClientRect().top) + ' ' + Math.round(first.getBoundingClientRect().width) + 'x' + Math.round(first.getBoundingClientRect().height)) : ''};})(), " +
        "clock: text('.clock'), " +
        "cpu: text('.sm-cpu-pct'), " +
        "mem: text('.sm-mem-pct'), " +
        "weather: text('.wx-temp'), " +
        "weatherCity: text('.wx-city'), " +
        "countdown: text('.cd-days'), " +
        "calendarCells: deepAll(document,'.cal-grid .cell:not(.blank)').length, " +
        "tokenUsage: text('.tu'), " +
        "wallpaper: (function(){var l=document.getElementById('wallpaper-layer');" +
        "return (getComputedStyle(l).backgroundImage || '').slice(0, 120);})(), " +
        "backdrop: (getComputedStyle(document.documentElement).getPropertyValue('--card-backdrop') || '').trim().slice(0, 40), " +
        "title: document.title, " +
        "csp: JSON.stringify(window.__smCspViolations || [])});})()";

    /// <summary>页面自检脚本：插件注册数与数据桥往返（验证插件确实能调到宿主）。</summary>
    private const string BridgeSelfCheckStart =
        "window.__smBridge = { state: 'pending' };" +
        "try {" +
        "  window.ScreenMate.bridge.call('settings.get', { pluginId: 'clock' }).then(function (r) {" +
        "    window.__smBridge = { state: 'ok', keys: Object.keys(r || {}) };" +
        "  }, function (e) {" +
        "    window.__smBridge = { state: 'error', message: String(e) };" +
        "  });" +
        "} catch (e) {" +
        "  window.__smBridge = { state: 'error', message: String(e) };" +
        "}" +
        "JSON.stringify({ registered: (window.ScreenMate && window.ScreenMate.plugins ? window.ScreenMate.plugins.length : 0) })";

    private const string BridgeSelfCheckRead =
        "JSON.stringify(window.__smBridge || { state: 'missing' })";

    /// <summary>立即跑一次页面自检并返回结果（调试用：看页面此刻的真实状态）。</summary>
    public async Task<string> RunSelfCheckAsync()
    {
        var core = _core;
        if (core is null)
        {
            return "{\"state\":\"no-webview\"}";
        }

        if (!_diagnostics)
        {
            return "{\"state\":\"diagnostics-disabled\"}";
        }

        try
        {
            return await core.ExecuteScriptAsync(SelfCheckScript);
        }
        catch (Exception ex)
        {
            return $"{{\"state\":\"error\",\"message\":\"{ex.Message.Replace("\"", "'")}\"}}";
        }
    }

    /// <summary>释放 WebView2（不释放的话浏览器子进程会在退出后残留）。</summary>
    public void Dispose()
    {
        var view = _view;
        var core = _core;
        _view = null;
        _core = null;

        try
        {
            core?.Stop();
        }
        catch (Exception ex)
        {
            _log.Warn($"停止 WebView2 失败：{ex.Message}");
        }

        try
        {
            // WPF 的 WebView2 控件实现了 IDisposable：释放它会一并回收浏览器子进程。
            view?.Dispose();
        }
        catch (Exception ex)
        {
            _log.Warn($"释放 WebView2 失败：{ex.Message}");
        }
    }

    /// <summary>重新映射一个虚拟主机目录（运行时换壁纸素材目录时用）。</summary>
    public void MapVirtualFolder(string host, string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return;
        }

        // WebView2 对象只能在 UI 线程使用。
        _dispatcher.InvokeAsync(() => TryUseCore(
            core => core.SetVirtualHostNameToFolderMapping(host, folder, CoreWebView2HostResourceAccessKind.Allow),
            "重映射虚拟目录"));
    }

    /// <summary>
    /// 按当前设置把运行时配置（列数、性能档位）推给页面。
    /// 页面就绪时与设置保存后调用；**不重新导航**（旧实现 Navigate 会重建 100 张卡）。
    /// </summary>
    public void SendRuntimeConfig(int columns, string? performanceTier)
    {
        SendEvent("runtimeConfig", new
        {
            columns = columns <= 0 ? 0 : Math.Clamp(columns, 1, MaxColumns),
            performanceTier = PerformanceTiers.Normalize(performanceTier),
        });
    }

    /// <summary>
    /// 插件增删 / 排序 / 设置变更后的**增量**刷新：通知页面重拉 plugins.json，
    /// 由页面按 id 差异 mount / unmount / update（不再整页 Reload）。
    /// </summary>
    public void NotifyPluginsChanged() => SendEvent("pluginsChanged", new { });

    /// <summary>
    /// 设置 / 内容变更后的页面刷新：插件清单增量同步 + 布局重读 + 运行时配置。
    /// 替代旧的「Navigate / Reload 整页重载」（docs/research/10-scale-to-100-plugins.md）。
    /// </summary>
    public void RefreshContent(int? columns = null, string? performanceTier = null)
    {
        NotifyPluginsChanged();
        SendEvent("layoutChanged", new { });
        if (columns.HasValue)
        {
            SendRuntimeConfig(columns.Value, performanceTier);
        }
    }

    // 说明：旧的 ApplyColumns（Navigate 整页重载）已删除——会重建全部插件卡片；
    // 列数变更现在走 SendRuntimeConfig（页面收到 runtimeConfig 后只改 CSS 列数）。
    private static string BuildUrl(int columns, int stress = 0)
    {
        // 0 = 自动（前端按卡片数量与窗口尺寸算，layout-engine.js 的 autoColumns）。
        var url = $"https://{BuiltInHost}/index.html?columns={(columns <= 0 ? 0 : Math.Clamp(columns, 1, MaxColumns))}";
        if (stress > 0)
        {
            // 压测（docs/research/10 §6）：页面生成 stress 张合成卡片并开启性能度量。
            url += $"&stress={Math.Clamp(stress, 1, 200)}&perf=1";
        }

        return url;
    }

    /// <summary>向页面推送宿主事件（settingsChanged / inputModeChanged / visibilityChanged / wallpaperChanged）。</summary>
    public void SendEvent(string type, object payload)
    {
        // WebView2 只能在 UI 线程使用：后台线程（如壁纸轮播）推事件时切回 UI 线程。
        var json = JsonSerializer.Serialize(new { type, payload });
        _dispatcher.InvokeAsync(() => TryUseCore(core => core.PostWebMessageAsJson(json), "推送事件"));
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        var core = _core;
        if (core is null)
        {
            return;
        }

        try
        {
            await _bridge.HandleAsync(
                e.WebMessageAsJson,
                response => TryUseCore(c => c.PostWebMessageAsJson(response), "回复桥消息"));
        }
        catch (Exception ex)
        {
            _log.Error("数据桥消息处理失败。", ex);
        }
    }

    /// <summary>
    /// 用当前 WebView2 做一件事；控件已销毁/正在换窗口时**静默丢弃**，不抛。
    ///
    /// <para>必须不抛：渲染目标恢复会换掉整个容器窗口（docs/design/26），
    /// 旧 WebView2 上的在途桥消息回复时目标已经没了——<c>respond</c> 一抛，
    /// BridgeDispatcher 会把它当调用失败再回一次错，连环报两串错误。</para>
    /// </summary>
    private void TryUseCore(Action<CoreWebView2> action, string what)
    {
        var core = _core;
        if (core is null)
        {
            return;
        }

        try
        {
            action(core);
        }
        catch (Exception ex)
        {
            _log.Info($"{what}已丢弃（WebView2 已销毁或正在重建）：{ex.Message}");
        }
    }
}
