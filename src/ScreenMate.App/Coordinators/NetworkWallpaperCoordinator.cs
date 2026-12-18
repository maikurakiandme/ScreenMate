using System.Net;
using System.Net.Http;
using ScreenMate.Content;
using ScreenMate.Core.Settings;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 网络壁纸的接线层协调器（docs/design/44）：
/// 先拿现有可用缓存（或旧来源兜底）上屏 → 后台刷新 → 校验通过才替换并清旧缓存；
/// 失败按 15 / 30 / 60 分钟退避重试、成功 12 小时后刷新；设置页可手动 <see cref="RefreshNowAsync" />。
///
/// <para>刷新语义全在 <see cref="NetworkWallpaperCache" />（有单测）；这里只做
/// 时机、兜底切换、状态与日志，不重复实现纯逻辑。</para>
/// </summary>
public sealed class NetworkWallpaperCoordinator : IDisposable
{
    private sealed record SettingsSnapshot(
        WallpaperNetworkSource Source,
        int IntervalSeconds,
        WallpaperOrder Order,
        WallpaperFit Fit)
    {
        public WallpaperOptions ToOptions(string directory)
            => new(directory, IntervalSeconds, Order, Fit);
    }

    private readonly NetworkWallpaperCache _cache;
    private readonly Action<WallpaperOptions> _applyWallpaper;
    private readonly Action<string>? _log;
    private readonly Action<string>? _notify;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private Timer? _timer;
    private SettingsSnapshot? _snapshot;
    private SettingsSnapshot? _appliedSnapshot;
    private string? _appliedDirectory;
    private WallpaperNetworkSource _currentSource = WallpaperNetworkSource.None;
    private NetworkWallpaperStatus _status = NetworkWallpaperStatus.Empty;
    private int _variant;
    private int _consecutiveFailures;
    private bool _failureNotified;

    /// <param name="cacheRoot">缓存根目录（%APPDATA%\ScreenMate\wallpaper-cache）。</param>
    /// <param name="applyWallpaper">把最终壁纸选项应用给 WallpaperHost。</param>
    /// <param name="log">日志。</param>
    /// <param name="notify">托盘提示（可空；同一失败只提示一次）。</param>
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

    /// <summary>当前状态（设置页显示用）。</summary>
    public NetworkWallpaperStatus Status => _status;

    /// <summary>状态变化（可能来自后台线程；订阅方自己切 UI 线程）。</summary>
    public event Action<NetworkWallpaperStatus>? StatusChanged;

    /// <summary>
    /// 应用网络壁纸：立刻用可用缓存（没有则拿旧来源兜底）上屏，再按需后台刷新。
    /// 没选网络来源时返回 false（调用方走本地壁纸路径）。
    /// </summary>
    public async Task<bool> TryApplyAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        var source = NetworkWallpaperSources.NormalizeSource(settings.WallpaperNetworkSource);
        if (source == WallpaperNetworkSource.None)
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                StopTimerLocked();
                _currentSource = WallpaperNetworkSource.None;
                _snapshot = null;
                _appliedDirectory = null;
                _appliedSnapshot = null;
                _consecutiveFailures = 0;
                _failureNotified = false;
                SetStatus(NetworkWallpaperStatus.Empty);
            }
            finally
            {
                _gate.Release();
            }

            return false;
        }

        var snapshot = new SettingsSnapshot(
            source,
            settings.WallpaperIntervalSeconds,
            settings.WallpaperOrder,
            settings.WallpaperFit);

        var needsRefresh = false;
        var variant = 0;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var sourceChanged = source != _currentSource;
            if (sourceChanged)
            {
                _currentSource = source;
                _variant = 0;
                _consecutiveFailures = 0;
                _failureNotified = false;
            }

            _snapshot = snapshot;

            // 先上可用缓存：秒开；换来源且新来源还没缓存时，拿旧来源的可用缓存兜底（不黑屏）。
            var usable = _cache.CountUsable(source);
            if (usable > 0)
            {
                ApplyDirectoryLocked(_cache.DirectoryFor(source), snapshot, force: false);
            }
            else
            {
                var fallback = _cache.FindUsableDirectory(source);
                if (fallback is not null)
                {
                    ApplyDirectoryLocked(fallback, snapshot, force: false);
                }
            }

            if (_status.Source != source)
            {
                SetStatus(_status with { Source = source, Refreshing = false });
            }

            // 同一来源 + 已经刷过 + 有缓存：保存设置时只更新轮播参数，不重复联网。
            needsRefresh = sourceChanged || _status.LastAttemptLocal is null || usable == 0;
            variant = _variant;
        }
        finally
        {
            _gate.Release();
        }

        if (needsRefresh)
        {
            await RefreshCoreAsync(snapshot, variant, cancellationToken);
        }
        else
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                // 上次失败就按失败节奏继续重试（别把恢复重试推迟成 12 小时）。
                ScheduleLocked(_status.LastAttemptLocal is not null && !_status.LastSuccess
                    ? RetryDelay(Math.Max(1, _consecutiveFailures))
                    : TimeSpan.FromHours(12));
            }
            finally
            {
                _gate.Release();
            }
        }

        return true;
    }

    /// <summary>手动刷新当前（已保存的）来源，换一批图；返回刷新后的状态。</summary>
    public async Task<NetworkWallpaperStatus> RefreshNowAsync(CancellationToken cancellationToken = default)
    {
        SettingsSnapshot? snapshot;
        int variant;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            snapshot = _snapshot;
            if (snapshot is null || snapshot.Source == WallpaperNetworkSource.None)
            {
                return _status;
            }

            _variant++;
            variant = _variant;
            _failureNotified = false;
        }
        finally
        {
            _gate.Release();
        }

        await RefreshCoreAsync(snapshot, variant, cancellationToken);
        return _status;
    }

    /// <summary>网络壁纸被关掉（换回本地壁纸）：清空网络缓存，不用的图不留盘（与在途刷新串行）。</summary>
    public async Task ClearCacheAsync()
    {
        // 先作废快照（让在途刷新结果作废、不再上屏），再等在途刷新结束、最后清盘。
        await _gate.WaitAsync();
        try
        {
            StopTimerLocked();
            _currentSource = WallpaperNetworkSource.None;
            _snapshot = null;
            _appliedSnapshot = null;
            _appliedDirectory = null;
            _consecutiveFailures = 0;
            _failureNotified = false;
            SetStatus(NetworkWallpaperStatus.Empty);
        }
        finally
        {
            _gate.Release();
        }

        await _refreshGate.WaitAsync();
        try
        {
            await _gate.WaitAsync();
            try
            {
                _cache.ClearExcept(null);
                SetStatus(NetworkWallpaperStatus.Empty);
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task RefreshCoreAsync(SettingsSnapshot snapshot, int variant, CancellationToken cancellationToken)
    {
        await _refreshGate.WaitAsync(cancellationToken);
        try
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                if (_snapshot != snapshot)
                {
                    if (_status.Refreshing)
                    {
                        SetStatus(_status with { Refreshing = false });
                    }

                    return; // 已切到别的来源 / 已关掉：这次刷新作废。
                }

                SetStatus(_status with
                {
                    Source = snapshot.Source,
                    Refreshing = true,
                    Error = null,
                });
            }
            finally
            {
                _gate.Release();
            }

            NetworkWallpaperResult result;
            try
            {
                result = await _cache.RefreshAsync(
                    snapshot.Source,
                    DateTime.Today,
                    cancellationToken,
                    variant);
            }
            catch (OperationCanceledException)
            {
                await _gate.WaitAsync(CancellationToken.None);
                try
                {
                    SetStatus(_status with { Refreshing = false });
                }
                finally
                {
                    _gate.Release();
                }

                throw;
            }

            await _gate.WaitAsync(CancellationToken.None);
            try
            {
                if (_snapshot != snapshot)
                {
                    if (_status.Refreshing)
                    {
                        SetStatus(_status with { Refreshing = false });
                    }

                    return; // 刷新期间设置变了：结果作废（新来源的刷新会自己跑）。
                }

                var now = DateTime.Now;
                if (result.Success && result.Count > 0)
                {
                    // 新批次校验通过：上屏（即使目录没变也要重排，让轮播用上新的一批）。
                    ApplyDirectoryLocked(result.Directory, snapshot, force: true);

                    // 新来源已经上屏，才清掉别的来源缓存（失败时旧缓存要留着兜底）。
                    _cache.ClearExcept(snapshot.Source);

                    _consecutiveFailures = 0;
                    _failureNotified = false;
                    SetStatus(new NetworkWallpaperStatus(
                        snapshot.Source,
                        false,
                        true,
                        result.Count,
                        now,
                        now,
                        null,
                        _appliedDirectory));

                    _log?.Invoke($"网络壁纸已刷新：{result.Count} 张（{result.Directory}）"
                        + (result.Credits.Count > 0 ? $"；署名：{string.Join(" / ", result.Credits)}" : string.Empty));
                    ScheduleLocked(TimeSpan.FromHours(12));
                }
                else
                {
                    // 刷新失败：保留当前已上屏的图；当前目录不可用时找旧来源可用缓存兜底。
                    if (result.Count > 0)
                    {
                        ApplyDirectoryLocked(result.Directory, snapshot, force: false);
                    }
                    else
                    {
                        var fallback = _cache.FindUsableDirectory(snapshot.Source);
                        if (fallback is not null)
                        {
                            ApplyDirectoryLocked(fallback, snapshot, force: false);
                        }
                    }

                    SetStatus(new NetworkWallpaperStatus(
                        snapshot.Source,
                        false,
                        false,
                        result.Count,
                        now,
                        _status.LastSuccessLocal,
                        result.Error,
                        _appliedDirectory));

                    _log?.Invoke($"网络壁纸刷新失败（保留旧缓存）：{result.Error}");
                    if (!_failureNotified)
                    {
                        _failureNotified = true;
                        _notify?.Invoke($"网络壁纸没刷新成功：{result.Error}（保留上次的图）");
                    }

                    _consecutiveFailures++;
                    ScheduleLocked(RetryDelay(_consecutiveFailures));
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    /// <summary>失败重试退避：15 → 30 → 60 分钟封顶（别每 15 分钟无限打接口）。</summary>
    private static TimeSpan RetryDelay(int consecutiveFailures)
    {
        var minutes = consecutiveFailures <= 1
            ? 15
            : consecutiveFailures == 2 ? 30 : 60;
        return TimeSpan.FromMinutes(minutes);
    }

    /// <summary>应用某个素材目录（同目录且参数相同不重复应用，除非 <paramref name="force" />）。</summary>
    private void ApplyDirectoryLocked(string directory, SettingsSnapshot snapshot, bool force)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        if (!force
            && string.Equals(_appliedDirectory, directory, StringComparison.OrdinalIgnoreCase)
            && _appliedSnapshot == snapshot)
        {
            return;
        }

        _appliedDirectory = directory;
        _appliedSnapshot = snapshot;
        _applyWallpaper(snapshot.ToOptions(directory));
    }

    private void SetStatus(NetworkWallpaperStatus status)
    {
        _status = status;
        try
        {
            StatusChanged?.Invoke(status);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"网络壁纸状态回调失败：{ex.Message}");
        }
    }

    private void ScheduleLocked(TimeSpan due)
    {
        try
        {
            _timer ??= new Timer(
                _ => _ = OnTimerAsync(),
                null,
                Timeout.InfiniteTimeSpan,
                Timeout.InfiniteTimeSpan);
            _timer.Change(due, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // 正在退出。
        }
    }

    private void StopTimerLocked()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private async Task OnTimerAsync()
    {
        try
        {
            SettingsSnapshot? snapshot;
            int variant;
            await _gate.WaitAsync();
            try
            {
                snapshot = _snapshot;
                variant = _variant;
            }
            finally
            {
                _gate.Release();
            }

            if (snapshot is null || snapshot.Source == WallpaperNetworkSource.None)
            {
                return;
            }

            await RefreshCoreAsync(snapshot, variant, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"网络壁纸定时刷新失败：{ex.Message}");
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            _gate.Wait();
            try
            {
                StopTimerLocked();
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (ObjectDisposedException)
        {
            // 已释放。
        }

        _refreshGate.Dispose();
        _gate.Dispose();
    }

    /// <summary>生产取数：HttpClient GET（图片与 JSON 共用；跟随重定向；限制响应大小）。</summary>
    private sealed class HttpNetworkFetcher : INetworkFetcher
    {
        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                AllowAutoRedirect = false,
                ConnectTimeout = TimeSpan.FromSeconds(10),
            };
            var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(20),
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) ScreenMate");
            client.DefaultRequestHeaders.Accept.ParseAdd("*/*");
            return client;
        }

        /// <inheritdoc />
        public async Task<byte[]> GetAsync(string url, CancellationToken cancellationToken = default)
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            var contentLength = response.Content.Headers.ContentLength;
            if (contentLength > NetworkWallpaperCache.MaxImageBytes)
            {
                throw new IOException("响应过大");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + read > NetworkWallpaperCache.MaxImageBytes)
                {
                    throw new IOException("响应过大");
                }

                buffer.Write(chunk, 0, read);
            }

            return buffer.ToArray();
        }
    }
}
