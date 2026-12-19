using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using ScreenMate.Core.Bridge;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Plugins;

namespace ScreenMate.App.Hosting;

/// <summary>
/// R8 插件隔离的宿主侧实现（docs/archive/11-plugin-market.md §6.2）：每个插件一个独立虚拟主机
/// <c>https://p-&lt;label&gt;-&lt;hash&gt;.screenmate.local</c>，插件文件全部由
/// <see cref="OnWebResourceRequested" /> 按插件目录提供（frame.html 由宿主生成、自带 CSP 头）；
/// 插件 iframe 的消息按 <c>e.Source</c> 的 host 反查真实 pluginId 再进桥（<see cref="BridgeCaller.ForPlugin" />）。
///
/// <para>从 <see cref="DashboardHost" /> 抽出来：宿主本身已经接近 App 层单文件 600 行预算，
/// 这块是可独立读的边界（文件服务 + iframe 身份）。</para>
/// </summary>
internal sealed class PluginFrameHost
{
    private const string FramePath = "/__sm/frame.html";

    private readonly AppPaths _paths;
    private readonly BridgeDispatcher _bridge;
    private readonly IAppLog _log;

    private readonly object _gate = new();
    private readonly PluginHostMap _hosts = new();
    private readonly Dictionary<string, FramePluginInfo> _plugins = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CoreWebView2Frame> _frames = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<CoreWebView2Frame> _allFrames = [];
    private readonly HashSet<string> _registeredFilterHosts = new(StringComparer.OrdinalIgnoreCase);

    private CoreWebView2? _core;
    private Dispatcher? _dispatcher;

    /// <summary>插件 iframe 的宿主侧信息（id → 目录 / 入口 / 样式）：WebResourceRequested 供文件用。</summary>
    private sealed record FramePluginInfo(string Id, string Directory, string Entry, string? Style, string Name);

    public PluginFrameHost(AppPaths paths, BridgeDispatcher bridge, IAppLog log)
    {
        _paths = paths;
        _bridge = bridge;
        _log = log;
    }

    /// <summary>绑定 WebView2（注册请求 / iframe 事件；可重复调用，换 WebView2 时切到新的）。</summary>
    public void Attach(CoreWebView2 core, Dispatcher dispatcher)
    {
        _core = core;
        _dispatcher = dispatcher;
        lock (_gate)
        {
            _registeredFilterHosts.Clear();
            _allFrames.Clear();
            _frames.Clear();
        }

        core.WebResourceRequested += OnWebResourceRequested;
        core.FrameCreated += OnFrameCreated;
        EnsureFilters();
    }

    /// <summary>按最新插件描述重建隔离主机登记表（host ⇄ id）与插件目录表，并注册新主机的请求过滤器。</summary>
    public void UpdatePlugins(IReadOnlyList<PluginDescriptor> descriptors, IReadOnlyList<PluginSource> sources)
    {
        var infos = new Dictionary<string, FramePluginInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var descriptor in descriptors)
        {
            var dir = ResolvePluginDirectory(sources, descriptor);
            if (dir is null)
            {
                _log.Warn($"找不到插件 {descriptor.Id} 的目录，已跳过其隔离主机登记。");
                continue;
            }

            infos[descriptor.Id] = new FramePluginInfo(
                descriptor.Id,
                dir,
                descriptor.EntryRelative,
                descriptor.StyleRelative,
                descriptor.Name);
        }

        lock (_gate)
        {
            _plugins.Clear();
            foreach (var pair in infos)
            {
                _plugins[pair.Key] = pair.Value;
            }

            _hosts.Rebuild(infos.Keys);
        }

        EnsureFilters();
    }

    /// <summary>描述符对应的插件目录：按来源反向找「目录下真有这份 manifest」的那个（用户插件覆盖内置同名时取后面那个）。</summary>
    private static string? ResolvePluginDirectory(IReadOnlyList<PluginSource> sources, PluginDescriptor descriptor)
    {
        for (var i = sources.Count - 1; i >= 0; i--)
        {
            var candidate = Path.Combine(sources[i].Directory, descriptor.Id);
            if (File.Exists(Path.Combine(candidate, "manifest.json")))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>给每个插件主机登记 WebResourceRequested 过滤器（每个主机一次；WebView2 只能在 UI 线程用）。</summary>
    private void EnsureFilters()
    {
        var core = _core;
        var dispatcher = _dispatcher;
        if (core is null || dispatcher is null)
        {
            return; // WebView2 就绪前调用：Attach 时会再调一次
        }

        List<string> pending;
        lock (_gate)
        {
            pending = _hosts.Hosts.Where(h => !_registeredFilterHosts.Contains(h)).ToList();
            foreach (var host in pending)
            {
                _registeredFilterHosts.Add(host);
            }
        }

        if (pending.Count == 0)
        {
            return;
        }

        dispatcher.InvokeAsync(() =>
        {
            var current = _core;
            if (current is null)
            {
                return;
            }

            try
            {
                foreach (var host in pending)
                {
                    current.AddWebResourceRequestedFilter(
                        $"https://{host}/*",
                        CoreWebView2WebResourceContext.All);
                }
            }
            catch (Exception ex)
            {
                _log.Error("注册插件主机请求过滤器失败。", ex);
            }
        });
    }

    /// <summary>
    /// 插件主机的全部请求由宿主提供：frame.html 是宿主生成的（自带 CSP 头），
    /// sdk.js / tokens.css 取随包 web 目录，其余文件从该插件目录读（路径越界一律拒绝）。
    /// </summary>
    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var core = _core;
        if (core is null)
        {
            return;
        }

        if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri))
        {
            RespondText(core, e, 400, "Bad Request", "bad uri");
            return;
        }

        var pluginId = _hosts.ResolvePluginId(uri.Host);
        if (pluginId is null)
        {
            // 不是插件主机（例如壁纸主机 screenmate.wall.local）→ 直接放过，
            // 不能回 404 把别的处理器已经设好的响应覆盖掉（WebResourceRequested 是全体订阅者广播）。
            return;
        }

        if (!_plugins.TryGetValue(pluginId, out var info))
        {
            RespondText(core, e, 404, "Not Found", "unknown plugin host");
            return;
        }

        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        if (path == FramePath)
        {
            RespondCore(core, e, 200, "OK", BuildFrameHtml(info), "text/html; charset=utf-8", FrameCspHeader, frameCsp: true);
            return;
        }

        if (path == "/__sm/sdk.js")
        {
            ServeWebFile(core, e, Path.Combine("js", "plugin-frame-sdk.js"), "text/javascript; charset=utf-8");
            return;
        }

        if (path == "/__sm/tokens.css")
        {
            ServeWebFile(core, e, Path.Combine("css", "tokens.css"), "text/css; charset=utf-8");
            return;
        }

        if (TryResolvePluginFile(info.Directory, path, out var fullPath, out var mime))
        {
            ServeFile(core, e, fullPath, mime);
            return;
        }

        RespondText(core, e, 404, "Not Found", "not found");
    }

    private void ServeWebFile(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e, string relative, string mime)
    {
        var full = Path.Combine(_paths.WebRoot, relative);
        if (!File.Exists(full))
        {
            RespondText(core, e, 404, "Not Found", "missing app asset");
            return;
        }

        ServeFile(core, e, full, mime);
    }

    private static void ServeFile(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e, string fullPath, string mime)
    {
        try
        {
            var bytes = File.ReadAllBytes(fullPath);
            RespondCore(core, e, 200, "OK", bytes, mime, FrameCspHeader, frameCsp: false);
        }
        catch (Exception)
        {
            RespondText(core, e, 404, "Not Found", "unreadable");
        }
    }

    private static void RespondText(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e, int status, string reason, string text)
        => RespondCore(core, e, status, reason, Encoding.UTF8.GetBytes(text), "text/plain; charset=utf-8", FrameCspHeader, frameCsp: false);

    private static void RespondCore(
        CoreWebView2 core,
        CoreWebView2WebResourceRequestedEventArgs e,
        int status,
        string reason,
        string text,
        string contentType,
        string extraHeaders,
        bool frameCsp)
        => RespondCore(core, e, status, reason, Encoding.UTF8.GetBytes(text), contentType, extraHeaders, frameCsp);

    private static void RespondCore(
        CoreWebView2 core,
        CoreWebView2WebResourceRequestedEventArgs e,
        int status,
        string reason,
        byte[] body,
        string contentType,
        string extraHeaders,
        bool frameCsp)
    {
        var headers = $"Content-Type: {contentType}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff";
        if (frameCsp)
        {
            headers += $"\r\nContent-Security-Policy: {extraHeaders}";
        }

        e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(body), status, reason, headers);
    }

    /// <summary>iframe 文档的 CSP（真实响应头）：脚本/样式只许自身的隔离源；不允许直连网络（请求走宿主桥）。</summary>
    private const string FrameCspHeader =
        "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; "
        + "font-src 'self' data:; media-src 'self' data: blob:; connect-src 'none'; base-uri 'none'; form-action 'none'; "
        + "frame-ancestors https://screenmate.local";

    private const string FrameBaseCss = """
html { color-scheme: dark; }
html, body { margin: 0; padding: 0; background: transparent; }
html, body { height: 100%; }
body { font-family: var(--font-family-text); font-size: var(--font-size-body); line-height: var(--line-height-body); color: var(--text-primary); text-shadow: var(--glass-text-shadow, none); }
.sm-scope { display: flex; flex-direction: column; width: 100%; min-height: 0; overflow-y: auto; overflow-x: hidden; container-type: inline-size; }
.sm-content { flex: 1 1 auto; min-height: 0; min-width: 0; display: flex; flex-direction: column; }
.sm-content > * { flex: 1 1 auto; min-height: 0; min-width: 0; }
html[data-fill="1"] .sm-scope { height: 100%; }
""";

    private static string BuildFrameHtml(FramePluginInfo info)
    {
        var entry = HtmlEscape(info.Entry.TrimStart('/'));
        var style = info.Style is null
            ? string.Empty
            : $"<link rel=\"stylesheet\" href=\"/{HtmlEscape(info.Style.TrimStart('/'))}\" />\n";

        return $"""
<!doctype html>
<html lang="zh-CN" data-fill="0">
<head>
<meta charset="utf-8" />
<title>{HtmlEscape(info.Name)}</title>
<link rel="stylesheet" href="/__sm/tokens.css" />
<style>
{FrameBaseCss}
</style>
{style}</head>
<body>
<div class="sm-scope"><div class="sm-content" id="sm-root"></div></div>
<script src="/__sm/sdk.js"></script>
<script src="/{entry}"></script>
</body>
</html>
""";
    }

    private static string HtmlEscape(string text)
        => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    /// <summary>把插件主机上的请求路径映射到插件目录内的真实文件（拒绝 .. / 反斜杠 / 越界 / 盘符）。</summary>
    internal static bool TryResolvePluginFile(string pluginDir, string path, out string fullPath, out string mime)
    {
        fullPath = string.Empty;
        mime = "application/octet-stream";

        var rel = path.TrimStart('/');
        if (rel.Length == 0 || rel.Contains("..", StringComparison.Ordinal) || rel.Contains('\\') || rel.Contains(':'))
        {
            return false;
        }

        string root;
        string candidate;
        try
        {
            root = Path.GetFullPath(pluginDir);
            candidate = Path.GetFullPath(Path.Combine(root, rel));
        }
        catch (Exception)
        {
            return false;
        }

        if (!candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!File.Exists(candidate))
        {
            return false;
        }

        fullPath = candidate;
        mime = MimeFor(Path.GetExtension(candidate));
        return true;
    }

    private static string MimeFor(string extension) => extension.ToLowerInvariant() switch
    {
        ".js" or ".mjs" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".html" or ".htm" => "text/html; charset=utf-8",
        ".txt" => "text/plain; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".ico" => "image/x-icon",
        ".woff" => "font/woff",
        ".woff2" => "font/woff2",
        ".ttf" => "font/ttf",
        _ => "application/octet-stream",
    };

    /// <summary>插件 iframe 创建：导航守卫（只许停在自己的 frame.html）+ 消息按来源 host 归属 pluginId。</summary>
    private void OnFrameCreated(object? sender, CoreWebView2FrameCreatedEventArgs e)
    {
        var frame = e.Frame;
        frame.NavigationStarting += (_, args) =>
        {
            if (IsAllowedFrameUri(args.Uri))
            {
                return;
            }

            args.Cancel = true;
            _log.Warn($"已拦截插件 iframe 导航：{args.Uri}");
        };

        lock (_gate)
        {
            _allFrames.Add(frame);
        }

        frame.WebMessageReceived += async (_, args) => await OnFrameMessageAsync(frame, args);
        frame.Destroyed += (_, _) =>
        {
            lock (_gate)
            {
                _allFrames.Remove(frame);
                foreach (var pair in _frames.ToList())
                {
                    if (ReferenceEquals(pair.Value, frame))
                    {
                        _frames.Remove(pair.Key);
                    }
                }
            }
        };
    }

    private bool IsAllowedFrameUri(string? uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        if (string.Equals(parsed.Scheme, "about", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && _hosts.ResolvePluginId(parsed.Host) is not null
            && parsed.AbsolutePath == FramePath;
    }

    private async Task OnFrameMessageAsync(CoreWebView2Frame frame, CoreWebView2WebMessageReceivedEventArgs args)
    {
        // 身份只认消息来源 host（e.Source）→ 真实 pluginId；插件 payload 里写的 pluginId 一律被覆盖。
        var host = Uri.TryCreate(args.Source, UriKind.Absolute, out var uri) ? uri.Host : null;
        var pluginId = _hosts.ResolvePluginId(host);
        if (pluginId is null)
        {
            _log.Warn($"已忽略来历不明的插件消息：source={args.Source}");
            return;
        }

        lock (_gate)
        {
            _frames[pluginId] = frame;
        }

        try
        {
            await _bridge.HandleAsync(
                args.WebMessageAsJson,
                response => SendToFrame(frame, response),
                BridgeCaller.ForPlugin(pluginId));
        }
        catch (Exception ex)
        {
            _log.Error($"插件 {pluginId} 的桥消息处理失败。", ex);
        }
    }

    private void SendToFrame(CoreWebView2Frame frame, string json)
    {
        try
        {
            frame.PostWebMessageAsJson(json);
        }
        catch (Exception ex)
        {
            _log.Info($"插件桥回复已丢弃（iframe 已销毁）：{ex.Message}");
        }
    }

    /// <summary>
    /// 诊断 / 冒烟用：在每个插件 iframe 里执行一段脚本读文本（页面跨源读不到 iframe 内容，只有宿主能读）。
    /// 返回 <c>[{"id":"clock","text":"…"}]</c> 的 JSON；id 取 iframe 的 name（<c>sm-&lt;id&gt;</c>，由宿主页面设置）。
    /// </summary>
    public async Task<string> CollectFrameReportAsync()
    {
        List<CoreWebView2Frame> frames;
        lock (_gate)
        {
            frames = _allFrames.ToList();
        }

        var results = new List<object>();
        foreach (var frame in frames)
        {
            try
            {
                var name = frame.Name;
                var raw = await frame.ExecuteScriptAsync(
                    "(function(){var c=document.querySelector('.sm-content')||document.body;"
                    + "return c?(c.textContent||'').trim().replace(/\\\\s+/g,' ').slice(0,60):'';})()");
                results.Add(new
                {
                    id = name.StartsWith("sm-", StringComparison.Ordinal) ? name[3..] : name,
                    text = raw,
                });
            }
            catch (Exception ex)
            {
                results.Add(new { error = ex.Message });
            }
        }

        return JsonSerializer.Serialize(results);
    }
}
