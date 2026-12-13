using System.Net.Http;
using ScreenMate.Content;
using ScreenMate.Core.Settings;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 网络壁纸的接线层协调器：选了网络来源 → 下载到本地缓存 → 把缓存目录当「文件夹壁纸」
/// 交给现有轮播管线（<c>WallpaperHost</c> 零改动）。
///
/// <para>刷新时机：设置保存 / 启动应用时 + 每 12 小时一次（必应近 8 天、Picsum 按日种子，
/// 一天刷一次足够；12 小时是「跨天早点换上新图」的余量）。</para>
///
/// <para>断网 / 拉取失败：旧缓存原样保留（<see cref="NetworkWallpaperCache" /> 的语义），
/// 壁纸不消失；结果只记日志与托盘提示，不抛。</para>
/// </summary>
public sealed class NetworkWallpaperCoordinator : IDisposable
{
    private readonly NetworkWallpaperCache _cache;
    private readonly Action<WallpaperOptions> _applyWallpaper;
    private readonly Action<string>? _log;
    private readonly Action<string>? _notify;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Timer? _refreshTimer;
    private WallpaperNetworkSource _currentSource;

    /// <param name="cacheRoot">缓存根目录（%APPDATA%\ScreenMate\wallpaper-cache）。</param>
    /// <param name="applyWallpaper">把最终壁纸选项应用给 WallpaperHost。</param>
    /// <param name="log">日志。</param>
    /// <param name="notify">托盘提示（可空；刷新失败提示一次）。</param>
    public NetworkWallpaperCoordinator(
        string cacheRoot,
        Action<WallpaperOptions> applyWallpaper,
        Action<string>? log = null,
        Action<string>? notify = null)
    {
        _cache = new NetworkWallpaperCache(
            cacheRoot,
            new HttpNetworkFetcher(),
            log);
        _applyWallpaper = applyWallpaper;
        _log = log;
        _notify = notify;
    }

    /// <summary>
    /// 应用网络壁纸：刷新缓存 → 以缓存目录作为文件夹壁纸应用。
    /// 没选网络来源时返回 false（调用方走本地壁纸路径）。
    /// </summary>
    /// <param name="settings">当前设置。</param>
    /// <param name="cancellationToken">取消。</param>
    public async Task<bool> TryApplyAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        var source = settings.WallpaperNetworkSource;
        if (source == WallpaperNetworkSource.None)
        {
            StopTimer();
            return false;
        }

        if (source != _currentSource)
        {
            // 换来源：旧来源的缓存不再服务任何人，清掉（当前来源的旧图不动，断网还能看）。
            // 闲置缓存不许累积（docs/research/08「缓存清理」）。
            _cache.ClearExcept(source);
            _currentSource = source;
        }

        await RefreshAndApplyAsync(settings, cancellationToken);
        EnsureTimer();
        return true;
    }

    /// <summary>网络壁纸被关掉（换回本地壁纸）：清空网络缓存，不用的图不留盘（与在途刷新串行）。</summary>
    public async Task ClearCacheAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _cache.ClearExcept(null);
            _currentSource = WallpaperNetworkSource.None;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>定时刷新（12 小时）：拿到新的一批图就重新应用。</summary>
    private void EnsureTimer()
    {
        _refreshTimer ??= new Timer(
            _ => _ = SafeRefreshAsync(),
            null,
            TimeSpan.FromHours(12),
            TimeSpan.FromHours(12));
    }

    private void StopTimer()
    {
        _refreshTimer?.Dispose();
        _refreshTimer = null;
    }

    private async Task SafeRefreshAsync()
    {
        try
        {
            // 定时刷新只重拉缓存并重新上屏；轮播参数沿用设置文件里的当前值由调用方传，
            // 这里只关心「换上新的一批图」。
            await RefreshAndApplyAsync(new AppSettings
            {
                WallpaperNetworkSource = _currentSource,
            });
        }
        catch (Exception ex)
        {
            _log?.Invoke($"网络壁纸定时刷新失败：{ex.Message}");
        }
    }

    private async Task RefreshAndApplyAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var result = await _cache.RefreshAsync(
                settings.WallpaperNetworkSource,
                DateTime.Today,
                cancellationToken);

            if (!result.Success)
            {
                _notify?.Invoke($"网络壁纸没刷新成功：{result.Error}（保留上次的图）");
                _log?.Invoke($"网络壁纸刷新失败（保留旧缓存）：{result.Error}");
            }
            else
            {
                _log?.Invoke($"网络壁纸已刷新：{result.Count} 张（{result.Directory}）"
                    + (result.Credits.Count > 0 ? $"；署名：{string.Join(" / ", result.Credits)}" : string.Empty));
            }

            // 成功与否都用缓存目录上屏：失败时目录里是旧图（还在轮播），成功时是新的一批。
            if (Directory.Exists(result.Directory)
                && Directory.EnumerateFiles(result.Directory).Any(f => !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)))
            {
                _applyWallpaper(new WallpaperOptions(
                    result.Directory,
                    settings.WallpaperIntervalSeconds,
                    WallpaperOrder.Sequential,
                    settings.WallpaperFit));
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        StopTimer();
        _gate.Dispose();
    }

    /// <summary>生产取数：HttpClient GET（图片与 JSON 共用；跟随重定向，Picsum 靠它）。</summary>
    private sealed class HttpNetworkFetcher : INetworkFetcher
    {
        private static readonly HttpClient Http = new()
        {
            Timeout = TimeSpan.FromSeconds(30),
        };

        /// <inheritdoc />
        public async Task<byte[]> GetAsync(string url, CancellationToken cancellationToken = default)
        {
            using var response = await Http.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsByteArrayAsync(cancellationToken);
        }
    }
}
