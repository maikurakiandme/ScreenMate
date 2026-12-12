using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using ScreenMate.Core.Bridge;
using ScreenMate.Core.Diagnostics;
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
    /// 诊断模式：开启后执行页面自检、数据桥自检、视频帧率探测并允许 DevTools。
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

    public async Task EnsureReadyAsync(Microsoft.Web.WebView2.Wpf.WebView2 view, int columns = 4, string? wallpaperFolder = null)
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
        core.SetVirtualHostNameToFolderMapping(
            UserHost,
            _paths.UserPluginsRoot,
            CoreWebView2HostResourceAccessKind.DenyCors);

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
        // 只要顶层被导航到任意外部站点（插件一个 location.href=，或壁纸页经 popup 链路），
        // 那个页面就能自报内置插件 id 调 net.fetchSecret（用你的 Key 打白名单域名）、
        // settings.get 读别人插件的设置、tray.publish 伪造托盘内容。
        // 网页壁纸是 <iframe>（沙箱 + 跨源），不受影响：NavigationStarting 只管顶层，iframe 走 FrameCreated。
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

            try
            {
                // 视频壁纸的实际呈现帧率（真副屏掉帧复核用）。
                // 注意：ExecuteScriptAsync 不会 await Promise（会返回 Promise 对象的 "{}"），
                // 所以改成「页面内测量 → 结果挂在 window 上 → 主机轮询读取」。
                await core.ExecuteScriptAsync(VideoFpsStartScript);
                var fps = "{\"state\":\"timeout\"}";
                for (var i = 0; i < 40; i++)
                {
                    await Task.Delay(500);
                    fps = await core.ExecuteScriptAsync(VideoFpsReadScript);
                    if (!fps.Contains("pending", StringComparison.Ordinal))
                    {
                        break;
                    }
                }

                _log.Info($"视频壁纸帧率：{fps}");
            }
            catch (Exception ex)
            {
                _log.Error("视频壁纸帧率探测失败。", ex);
            }
        };
        core.ProcessFailed += (_, e) => _log.Error($"WebView2 进程崩溃：{e.ProcessFailedKind} / {e.ExitCode}");

        core.Navigate(BuildUrl(columns));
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
    private const string SelfCheckScript =
        "JSON.stringify({plugins: document.querySelectorAll('.plugin').length, " +
        "layout: (function(){var g=document.getElementById('grid');" +
        "var first=document.querySelector('.plugin');" +
        "return {mode: g ? g.className : '', editable: document.querySelectorAll('.plugin.sm-editable').length, " +
        "bar: !!document.querySelector('.sm-layout-bar'), " +
        "grid: !!document.querySelector('.sm-grid-overlay'), selected: document.querySelectorAll('.plugin.sm-selected').length, " +
        "first: first ? (Math.round(first.getBoundingClientRect().left) + ',' + Math.round(first.getBoundingClientRect().top) + ' ' + Math.round(first.getBoundingClientRect().width) + 'x' + Math.round(first.getBoundingClientRect().height)) : ''};})(), " +
        "clock: (document.querySelector('.clock') || {}).textContent || '', " +
        "cpu: (document.querySelector('.cpu-value') || {}).textContent || '', " +
        "mem: (document.querySelector('.mem-value') || {}).textContent || '', " +
        "weather: (document.querySelector('.wx-temp') || {}).textContent || '', " +
        "weatherCity: (document.querySelector('.wx-city') || {}).textContent || '', " +
        "countdown: (document.querySelector('.cd-days') || {}).textContent || '', " +
        "calendarCells: document.querySelectorAll('.cal-grid .cell:not(.blank)').length, " +
        "tokenUsage: (document.querySelector('.tu') || {}).textContent || '', " +
        "wallpaper: (function(){var l=document.getElementById('wallpaper-layer');var f=l.querySelector('iframe');" +
        "if(f){return 'web:'+f.src.slice(0, 120);}var v=l.querySelector('video');" +
        "if(v){return 'video:'+(v.currentTime>0?'playing':'paused')+':'+Math.round(v.currentTime)+'s';}" +
        "return (getComputedStyle(l).backgroundImage || '').slice(0, 120);})(), " +
        "title: document.title, " +
        "csp: JSON.stringify(window.__smCspViolations || [])})";

    /// <summary>页面自检脚本：插件注册数与数据桥往返（验证插件确实能调到宿主）。</summary>
    /// <summary>
    /// 视频壁纸帧率探测（第一步）：在页内开始测量，3 秒后把结果写到 window.__smFps。
    /// 用 requestVideoFrameCallback 统计实际呈现帧数（不是解码帧率）。
    /// </summary>
    private const string VideoFpsStartScript =
    "(function(){" +
    "var v = document.querySelector('#wallpaper-layer video');" +
    "if (!v) { window.__smFps = {state:'no-video'}; return; }" +
    "if (v.paused) { window.__smFps = {state:'paused', currentTime: v.currentTime}; return; }" +
    "if (!v.requestVideoFrameCallback) { window.__smFps = {state:'unsupported', currentTime: v.currentTime}; return; }" +
    "window.__smFps = {state:'pending'};" +
    // 先等视频真的开始推进（还在解码首帧时测出来的帧率没有意义）。
    "var lastT = v.currentTime;" +
    "function waitStart(){" +
    "  if (v.currentTime > lastT + 0.05) { measure(0, []); return; }" +
    "  lastT = v.currentTime;" +
    "  setTimeout(waitStart, 200);" +
    "}" +
    // 连测 3 轮，每轮 2 秒，取最好的一轮：首轮可能还在解码/缓冲，会偏低。
    "function measure(round, results){" +
    "  var frames = 0, t0 = performance.now();" +
    "  function step(){" +
    "    frames++;" +
    "    var elapsed = performance.now() - t0;" +
    "    if (elapsed < 2000) { v.requestVideoFrameCallback(step); return; }" +
    "    var fps = Math.round(frames / (elapsed / 1000) * 10) / 10;" +
    "    results.push(fps);" +
    "    if (results.length < 3) { measure(round + 1, results); return; }" +
    "    var best = Math.max.apply(null, results);" +
    "    var sorted = results.slice().sort(function (a, b) { return a - b; });" +
    "    window.__smFps = {state:'ok', fps: best, median: sorted[Math.floor(sorted.length / 2)], rounds: results," +
    "      width: v.videoWidth, height: v.videoHeight, currentTime: Math.round(v.currentTime)};" +
    "  }" +
    "  v.requestVideoFrameCallback(step);" +
    "}" +
    "waitStart();" +
    "})()";

    /// <summary>视频壁纸帧率探测（第二步）：读回页内测量结果。</summary>
    private const string VideoFpsReadScript =
    "JSON.stringify(window.__smFps || {state:'missing'})";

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

    /// <summary>按当前设置重新导航（列数等配置随 URL 传入，页面状态保持无服务端依赖）。</summary>
    public void ApplyColumns(int columns)
        => _dispatcher.InvokeAsync(() => TryUseCore(core => core.Navigate(BuildUrl(columns)), "重新导航"));

    private static string BuildUrl(int columns)
        // 0 = 自动（前端按卡片数量与窗口尺寸算，layout-engine.js 的 autoColumns）。
        => $"https://{BuiltInHost}/index.html?columns={(columns <= 0 ? 0 : Math.Clamp(columns, 1, 6))}";

    /// <summary>重新加载仪表盘（插件变更后调用）。</summary>
    public void Reload() => _dispatcher.InvokeAsync(() => TryUseCore(core => core.Reload(), "重新加载"));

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
