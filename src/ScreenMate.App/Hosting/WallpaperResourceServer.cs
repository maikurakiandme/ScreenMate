using Microsoft.Web.WebView2.Core;
using ScreenMate.Content;
using ScreenMate.Core.Diagnostics;

namespace ScreenMate.App.Hosting;

/// <summary>
/// 壁纸虚拟主机（<c>https://screenmate.wall.local/文件名</c>）的动态资源服务：
/// 按 <see cref="WallpaperHost.RootFolder" /> 当前指向的素材目录提供文件。
///
/// <para><b>为什么不用 <c>SetVirtualHostNameToFolderMapping</c></b>：WebView2 的虚拟目录映射
/// 运行时改了要刷新文档才生效（issue #2113），旧实现换来源 / 换本地文件夹后页面仍拿旧目录 → 404 黑屏。
/// 这里改由 <c>WebResourceRequested</c> 每次请求现查当前目录，路径解析走
/// <see cref="WallpaperPathResolver" />（有单测，拒绝越界与子目录）。</para>
/// </summary>
internal sealed class WallpaperResourceServer
{
    private const long MaxFileBytes = 200L * 1024 * 1024;

    private readonly Func<string?> _rootProvider;
    private readonly IAppLog _log;
    private CoreWebView2? _core;

    public WallpaperResourceServer(Func<string?> rootProvider, IAppLog log)
    {
        _rootProvider = rootProvider;
        _log = log;
    }

    /// <summary>给 WebView2 登记壁纸主机的请求过滤器与处理（每次换 WebView2 都要调）。</summary>
    public void Attach(CoreWebView2 core)
    {
        _core = core;
        try
        {
            core.AddWebResourceRequestedFilter(
                $"https://{WallpaperHost.VirtualHost}/*",
                CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += OnWebResourceRequested;
        }
        catch (Exception ex)
        {
            _log.Error("注册壁纸主机请求过滤器失败。", ex);
        }
    }

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var core = sender as CoreWebView2 ?? _core;
        if (core is null)
        {
            return;
        }

        if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri)
            || !uri.Host.Equals(WallpaperHost.VirtualHost, StringComparison.OrdinalIgnoreCase))
        {
            return; // 不是壁纸主机的请求，交给别的处理器（插件主机等）。
        }

        if (!WallpaperPathResolver.TryResolve(_rootProvider(), uri.AbsolutePath, out var fullPath, out var mime))
        {
            _log.Warn($"壁纸资源找不到：{uri.AbsolutePath}");
            Respond(core, e, 404, "Not Found", "text/plain; charset=utf-8", "not found");
            return;
        }

        try
        {
            var info = new FileInfo(fullPath);
            if (info.Length == 0 || info.Length > MaxFileBytes)
            {
                Respond(core, e, 404, "Not Found", "text/plain; charset=utf-8", "too large");
                return;
            }

            byte[] bytes;
            using (var stream = new FileStream(
                       fullPath,
                       FileMode.Open,
                       FileAccess.Read,
                       FileShare.ReadWrite | FileShare.Delete))
            {
                bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
            }

            // Access-Control-Allow-Origin：壁纸主机是独立源，页面用 crossOrigin=anonymous 加载图片后
            // 要往 canvas 里画（预烤模糊纹理 + 智能卡片底色取色）。没有这个头会被 CORS 拦掉。
            e.Response = core.Environment.CreateWebResourceResponse(
                new MemoryStream(bytes),
                200,
                "OK",
                $"Content-Type: {mime}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nAccess-Control-Allow-Origin: https://{DashboardHost.BuiltInHost}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Respond(core, e, 404, "Not Found", "text/plain; charset=utf-8", "unreadable");
        }
    }

    private static void Respond(
        CoreWebView2 core,
        CoreWebView2WebResourceRequestedEventArgs e,
        int status,
        string reason,
        string contentType,
        string text)
    {
        var body = System.Text.Encoding.UTF8.GetBytes(text);
        e.Response = core.Environment.CreateWebResourceResponse(
            new MemoryStream(body),
            status,
            reason,
            $"Content-Type: {contentType}\r\nCache-Control: no-store");
    }
}
