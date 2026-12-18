using ScreenMate.Content;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Settings;

namespace ScreenMate.App.Hosting;

/// <summary>
/// 壁纸宿主：把「本地图片 / 图片文件夹 / 网络缓存目录」变成副屏背景层。
/// 素材由宿主 <see cref="WallpaperResourceServer" /> 经虚拟主机 <c>screenmate.wall.local</c> 动态提供
/// （不再用 WebView2 虚拟目录映射：运行时改目录要刷新文档才生效，换来源会 404 黑屏，docs/design/44 §二）。
/// </summary>
public sealed class WallpaperHost : IDisposable
{
    public const string VirtualHost = "screenmate.wall.local";

    private readonly DashboardHost _dashboard;
    private readonly IAppLog _log;
    private readonly object _gate = new();
    private WallpaperCatalog? _catalog;
    private WallpaperOptions _options = WallpaperOptions.Empty;
    private System.Threading.Timer? _timer;
    private bool _rotating;
    private string? _currentFile;

    public WallpaperHost(DashboardHost dashboard, IAppLog log)
    {
        _dashboard = dashboard;
        _log = log;

        // 动态资源服务按这个回调找当前素材根目录（WallpaperResourceServer 已挂在 DashboardHost 上）。
        _dashboard.WallpaperFolderProvider = () => RootFolder;
    }

    /// <summary>素材根目录（空 = 无壁纸）。</summary>
    public string RootFolder
    {
        get
        {
            lock (_gate)
            {
                return _catalog?.RootFolder ?? string.Empty;
            }
        }
    }

    public bool HasWallpaper
    {
        get
        {
            lock (_gate)
            {
                return _catalog?.HasItems == true;
            }
        }
    }

    /// <summary>按新设置重建素材目录（设置保存后调用）。</summary>
    public void Apply(WallpaperOptions options)
    {
        var empty = false;
        var summary = string.Empty;
        var count = 0;
        var kind = WallpaperKind.None;
        var root = string.Empty;

        lock (_gate)
        {
            // 只停定时器，**不清 _rotating**：否则运行时 apply 后下面的 if (_rotating) 永远不成立，
            // 轮播从此永久停止且不推新图（docs/design/44 §二.4）。
            StopTimerLocked();

            _options = options;
            _catalog = new WallpaperCatalog(options);
            _currentFile = null;

            if (!_catalog.HasItems)
            {
                empty = true;
            }
            else
            {
                kind = _catalog.Kind;
                count = _catalog.Items.Count;
                root = _catalog.RootFolder;
                summary = $"壁纸：{kind}，素材 {count} 个（{root}）。";
            }

            if (!empty && _rotating)
            {
                StartRotationLocked();
            }
        }

        if (empty)
        {
            _dashboard.SendEvent("wallpaperCleared", new { });
            _log.Info("壁纸：无。");
            return;
        }

        _log.Info(summary);
    }

    /// <summary>开始轮播（接管上屏后调用）。</summary>
    public void StartRotation()
    {
        lock (_gate)
        {
            _rotating = true;
            StopTimerLocked();
            if (_catalog is null || !_catalog.HasItems)
            {
                return;
            }

            // 页面可能还没就绪，从头轮播并重发当前图。
            StartRotationLocked();
        }
    }

    public void StopRotation()
    {
        lock (_gate)
        {
            _rotating = false;
            StopTimerLocked();
        }
    }

    public void Dispose() => StopRotation();

    /// <summary>在锁内启动轮播并推当前图。</summary>
    private void StartRotationLocked()
    {
        var catalog = _catalog;
        if (catalog is null || !catalog.HasItems)
        {
            return;
        }

        catalog.Reset();
        _currentFile = null;
        PushLocked();

        // 只有一项时不轮播（单张图片一直挂着）。
        if (catalog.Items.Count <= 1)
        {
            return;
        }

        // 间隔范围与设置页一致（5 秒 ~ 24 小时，Core 的 WallpaperInterval）；
        // 手改 settings.json 的越界值在这里夹，不让轮播空转或永不换图。
        var interval = TimeSpan.FromSeconds(Math.Clamp(_options.IntervalSeconds, WallpaperInterval.MinSeconds, WallpaperInterval.MaxSeconds));
        _timer?.Dispose();
        _timer = new System.Threading.Timer(_ => SafePush(), null, interval, interval);
    }

    private void StopTimerLocked()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private void SafePush()
    {
        try
        {
            lock (_gate)
            {
                PushLocked();
            }
        }
        catch (Exception ex)
        {
            _log.Error("壁纸轮播失败。", ex);
        }
    }

    private void PushLocked()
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
