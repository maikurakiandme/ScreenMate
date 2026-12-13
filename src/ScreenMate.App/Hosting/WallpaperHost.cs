using ScreenMate.Content;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Settings;

namespace ScreenMate.App.Hosting;

/// <summary>
/// 壁纸宿主：把「本地图片 / 图片文件夹」变成副屏背景层。
/// 素材通过 WebView2 虚拟主机 <c>screenmate.wall.local</c> 提供，页面用 CSS 背景图展示。
/// （视频与网页壁纸 2026-12-12 已删，归档说明见 docs/archive/06-web-wallpaper.md。）
/// </summary>
public sealed class WallpaperHost : IDisposable
{
    public const string VirtualHost = "screenmate.wall.local";

    private readonly DashboardHost _dashboard;
    private readonly IAppLog _log;
    private WallpaperCatalog? _catalog;
    private WallpaperOptions _options = WallpaperOptions.Empty;
    private System.Threading.Timer? _timer;
    private bool _rotating;
    private string? _currentFile;

    public WallpaperHost(DashboardHost dashboard, IAppLog log)
    {
        _dashboard = dashboard;
        _log = log;
    }

    /// <summary>素材根目录（空 = 无壁纸）。</summary>
    public string RootFolder => _catalog?.RootFolder ?? string.Empty;

    public bool HasWallpaper => _catalog?.HasItems == true;

    /// <summary>按新设置重建素材目录（设置保存后调用）。</summary>
    public void Apply(WallpaperOptions options)
    {
        StopRotation();

        _options = options;
        _catalog = new WallpaperCatalog(options);
        _currentFile = null;

        if (!_catalog.HasItems)
        {
            _dashboard.SendEvent("wallpaperCleared", new { });
            _log.Info("壁纸：无。");
            return;
        }

        _dashboard.MapVirtualFolder(VirtualHost, _catalog.RootFolder);
        _log.Info($"壁纸：{_catalog.Kind}，素材 {_catalog.Items.Count} 个（{_catalog.RootFolder}）。");

        // 原来在轮播就按新设置继续轮播。
        if (_rotating)
        {
            StartRotation();
        }
    }

    /// <summary>开始轮播（接管上屏后调用）。</summary>
    public void StartRotation()
    {
        _rotating = true;
        if (_catalog is null || !_catalog.HasItems)
        {
            return;
        }

        // 页面可能还没就绪，从头轮播并重发当前图。
        _catalog.Reset();
        _currentFile = null;
        Push();

        // 只有一项时不轮播（单张图片一直挂着）。
        if (_catalog.Items.Count <= 1)
        {
            return;
        }

        // 间隔范围与设置页一致（5 秒 ~ 24 小时，Core 的 WallpaperInterval）；
        // 手改 settings.json 的越界值在这里夹，不让轮播空转或永不换图。
        var interval = TimeSpan.FromSeconds(Math.Clamp(_options.IntervalSeconds, WallpaperInterval.MinSeconds, WallpaperInterval.MaxSeconds));
        _timer = new System.Threading.Timer(_ => SafePush(), null, interval, interval);
    }

    public void StopRotation()
    {
        _rotating = false;
        _timer?.Dispose();
        _timer = null;
    }

    public void Dispose() => StopRotation();

    private void SafePush()
    {
        try
        {
            Push();
        }
        catch (Exception ex)
        {
            _log.Error("壁纸轮播失败。", ex);
        }
    }

    private void Push()
    {
        var catalog = _catalog;
        if (catalog is null || !catalog.HasItems)
        {
            return;
        }

        var item = catalog.Advance();
        if (item is null || item.Path == _currentFile)
        {
            return;
        }

        _currentFile = item.Path;
        var name = Path.GetFileName(item.Path);
        var url = $"https://{VirtualHost}/{Uri.EscapeDataString(name)}";
        var fit = _options.Fit == WallpaperFit.Contain ? "contain" : "cover";
        _dashboard.SendEvent("wallpaperChanged", new { url, name, fit });
        _log.Info($"壁纸切换：{name}");
    }
}
