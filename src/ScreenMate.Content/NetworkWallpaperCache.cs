using System.Text;
using ScreenMate.Core.Settings;

namespace ScreenMate.Content;

/// <summary>网络取数抽象（生产实现是 HttpClient；测试注入假数据）。</summary>
public interface INetworkFetcher
{
    /// <summary>GET 一份内容（文本或二进制共用；失败抛异常）。</summary>
    Task<byte[]> GetAsync(string url, CancellationToken cancellationToken = default);
}

/// <summary>一次刷新的结果。</summary>
/// <param name="Success">是否刷到了当前计划里的可用图片（false = 没刷成功，但目录里可能仍有旧图可用）。</param>
/// <param name="Directory">缓存目录（可直接交给壁纸轮播当「文件夹」用）。</param>
/// <param name="Count">目录里可用图片总数（含旧缓存 / 兜底）。</param>
/// <param name="Credits">署名说明（给设置页/日志显示）。</param>
/// <param name="Error">失败原因（成功时为 null）。</param>
public sealed record NetworkWallpaperResult(
    bool Success,
    string Directory,
    int Count,
    IReadOnlyList<string> Credits,
    string? Error);

/// <summary>
/// 网络壁纸的<strong>缓存与刷新</strong>：把来源的下载计划落成缓存目录里的一组图片文件。
///
/// <para><b>架构（docs/design/44）</b>：下载到本地缓存 → 当作「文件夹壁纸」交给轮播管线；
/// 壁纸虚拟主机由宿主 <c>WallpaperResourceServer</c> 动态提供（不再依赖 WebView2 虚拟目录映射）。</para>
///
/// <para><b>校验与兜底</b>：
/// ① 下载与复用都过 <see cref="ImageFileValidator" />（拒收 HTML 错误页 / 空文件 / 坏缓存）；
/// ② 只有当前计划拿到足够可用图（≥ min(4, 计划数)）才清理计划外旧图，半批失败不删底图；
/// ③ 刷新失败保留旧缓存（断网壁纸不消失）；<see cref="FindUsableDirectory" /> 可在换来源失败时拿旧来源兜底。</para>
///
/// <para>取数走 <see cref="INetworkFetcher" />（生产 = HttpClient），刷新逻辑不碰真网也能单测。</para>
/// </summary>
public sealed class NetworkWallpaperCache
{
    /// <summary>单张图片大小上限（50MB，防止异常响应占满磁盘 / 内存）。</summary>
    public const int MaxImageBytes = 50 * 1024 * 1024;

    /// <summary>至少要拿到多少张当前计划的可用图才替换旧批次。</summary>
    public const int MinHealthyBatch = 4;

    private readonly string _cacheRoot;
    private readonly INetworkFetcher _fetcher;
    private readonly Action<string>? _log;

    /// <param name="cacheRoot">缓存根目录（每来源一个子目录）。</param>
    /// <param name="fetcher">取数实现。</param>
    /// <param name="log">日志（可空）。</param>
    public NetworkWallpaperCache(string cacheRoot, INetworkFetcher fetcher, Action<string>? log = null)
    {
        _cacheRoot = cacheRoot ?? throw new ArgumentNullException(nameof(cacheRoot));
        _fetcher = fetcher ?? throw new ArgumentNullException(nameof(fetcher));
        _log = log;
    }

    /// <summary>某来源的缓存目录。</summary>
    public string DirectoryFor(WallpaperNetworkSource source)
    {
        source = NetworkWallpaperSources.NormalizeSource(source);
        return Path.Combine(_cacheRoot, source.ToString().ToLowerInvariant());
    }

    /// <summary>某来源目录里现在有多少张可用图片。</summary>
    public int CountUsable(WallpaperNetworkSource source)
    {
        var directory = DirectoryFor(source);
        if (!Directory.Exists(directory))
        {
            return 0;
        }

        try
        {
            return Directory.EnumerateFiles(directory)
                .Count(f => !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                    && ImageFileValidator.IsValidImageFile(f));
        }
        catch (IOException)
        {
            return 0;
        }
    }

    /// <summary>
    /// 找另一个来源的可用缓存目录（换来源失败 / 启动时新来源拉不到 → 先用旧来源兜底，不黑屏）。
    /// 没有可用目录返回 null。
    /// </summary>
    public string? FindUsableDirectory(WallpaperNetworkSource except)
    {
        var keep = Path.GetFullPath(DirectoryFor(except));
        if (!Directory.Exists(_cacheRoot))
        {
            return null;
        }

        try
        {
            var candidates = Directory.EnumerateDirectories(_cacheRoot)
                .Where(d => !string.Equals(Path.GetFullPath(d), keep, StringComparison.OrdinalIgnoreCase))
                .Select(d => new
                {
                    Directory = d,
                    Valid = Directory.EnumerateFiles(d).Count(f =>
                        !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                        && ImageFileValidator.IsValidImageFile(f)),
                    Modified = SafeLastWriteUtc(d),
                })
                .Where(c => c.Valid > 0)
                .OrderByDescending(c => c.Modified)
                .ToList();

            return candidates.FirstOrDefault()?.Directory;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 刷新某来源：拉清单（如需）→ 下载缺的图 → 校验 → 够数才清掉不在计划里的旧图。
    /// 失败不抛（返回 Success=false，Count 可能仍 &gt; 0 表示旧缓存可用）。
    /// </summary>
    /// <param name="source">来源。</param>
    /// <param name="today">「今天」（小鸟壁纸翻页；测试可注入）。</param>
    /// <param name="cancellationToken">取消。</param>
    /// <param name="variant">刷新序号（同一天手动刷新换一批）。</param>
    public async Task<NetworkWallpaperResult> RefreshAsync(
        WallpaperNetworkSource source,
        DateTime today,
        CancellationToken cancellationToken = default,
        int variant = 0)
    {
        source = NetworkWallpaperSources.NormalizeSource(source);
        var directory = DirectoryFor(source);
        try
        {
            string? indexJson = null;
            var indexUrl = NetworkWallpaperSources.IndexUrlFor(source, today, variant);
            if (indexUrl is not null)
            {
                indexJson = Encoding.UTF8.GetString(await _fetcher.GetAsync(indexUrl, cancellationToken));
            }

            var plans = NetworkWallpaperSources.Plan(source, indexJson, today);
            if (plans.Count == 0)
            {
                RemoveInvalidFiles(directory);
                return Fail(directory, "来源没返回可用图片。", CountUsable(source));
            }

            Directory.CreateDirectory(directory);
            RemoveInvalidFiles(directory);

            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var credits = new List<string>();
            var availableInPlan = 0;
            foreach (var plan in plans)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var path = Path.Combine(directory, plan.FileName);
                keep.Add(plan.FileName);

                // 已有且校验通过 → 不重复拉（文件名带日期/图片 id，就是缓存键）。
                if (ImageFileValidator.IsValidImageFile(path))
                {
                    availableInPlan++;
                    AddCredit(credits, plan.Credit);
                    continue;
                }

                var bytes = await TryFetchImageAsync(plan, cancellationToken);
                if (bytes is null)
                {
                    continue;
                }

                // 先写临时文件再移入：中途断电/取消不会留下半张图。
                var temp = path + ".tmp";
                try
                {
                    await File.WriteAllBytesAsync(temp, bytes, cancellationToken);
                    File.Move(temp, path, overwrite: true);
                }
                catch (IOException ex)
                {
                    _log?.Invoke($"网络壁纸写盘失败 {plan.FileName}：{ex.Message}");
                    TryDelete(temp);
                    continue;
                }

                availableInPlan++;
                AddCredit(credits, plan.Credit);
                _log?.Invoke($"网络壁纸下载：{plan.FileName}（{bytes.Length / 1024} KB）");
            }

            // 清理不在当前计划里的旧图：**只在当前批次拿到足够可用图时才清**
            // （半批失败 / 换天断网时把旧图删光 → 壁纸消失）。
            var healthyEnough = availableInPlan >= Math.Min(MinHealthyBatch, plans.Count);
            if (healthyEnough)
            {
                foreach (var file in Directory.EnumerateFiles(directory))
                {
                    var name = Path.GetFileName(file);
                    if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    {
                        TryDeleteStaleTemp(file);
                        continue;
                    }

                    if (!keep.Contains(name))
                    {
                        TryDelete(file);
                    }
                }
            }
            else
            {
                foreach (var file in Directory.EnumerateFiles(directory, "*.tmp"))
                {
                    TryDeleteStaleTemp(file);
                }
            }

            var usable = CountUsable(source);
            if (availableInPlan == 0)
            {
                return Fail(directory, "图片都没下载成功（网络不通？）。", usable);
            }

            return new NetworkWallpaperResult(true, directory, usable, credits, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            RemoveInvalidFiles(directory);
            var message = ex is HttpRequestException or TaskCanceledException or TimeoutException
                ? "网络不通或超时"
                : ex.Message;
            return Fail(directory, message, CountUsable(source));
        }
    }

    /// <summary>
    /// 清掉「不再使用」的缓存目录：只留 <paramref name="keep" /> 一个来源（null = 全清）。
    /// 只在「新来源已成功上屏」或「关掉网络壁纸」时调；当前来源的目录<b>不动</b>。
    /// 被占用删不掉的下次再清，不抛。
    /// </summary>
    /// <param name="keep">要保留的来源（null = 全部清掉）。</param>
    public void ClearExcept(WallpaperNetworkSource? keep)
    {
        try
        {
            if (!Directory.Exists(_cacheRoot))
            {
                return;
            }

            var keepDir = keep is { } source
                ? Path.GetFullPath(DirectoryFor(NetworkWallpaperSources.NormalizeSource(source)))
                : null;
            foreach (var dir in Directory.EnumerateDirectories(_cacheRoot))
            {
                if (keepDir is not null
                    && string.Equals(Path.GetFullPath(dir), keepDir, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 正被壁纸层占用 / 权限不足：下次再清，不影响使用。
                    _log?.Invoke($"网络壁纸缓存清理跳过 {dir}：{ex.Message}");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Invoke($"网络壁纸缓存清理失败（下次再试）：{ex.Message}");
        }
    }

    /// <summary>删掉目录里校验不过的「图片」文件（HTML 错误页 / 空文件 / 半张图）。</summary>
    private void RemoveInvalidFiles(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                var name = Path.GetFileName(file);
                if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!ImageFileValidator.IsValidImageFile(file))
                {
                    _log?.Invoke($"网络壁纸发现损坏缓存，删除重下：{name}");
                    TryDelete(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Invoke($"网络壁纸清理损坏缓存失败：{ex.Message}");
        }
    }

    /// <summary>下载并校验一张图：先试首选 URL，失败再试备用 URL；都不行返回 null。</summary>
    private async Task<byte[]?> TryFetchImageAsync(NetworkImagePlan plan, CancellationToken cancellationToken)
    {
        var urls = plan.FallbackUrl is null ? new[] { plan.Url } : new[] { plan.Url, plan.FallbackUrl };
        foreach (var url in urls)
        {
            try
            {
                var bytes = await _fetcher.GetAsync(url, cancellationToken);
                if (bytes.Length == 0 || bytes.Length > MaxImageBytes)
                {
                    _log?.Invoke($"网络壁纸拒收：{plan.FileName}（大小异常 {bytes.Length} 字节）");
                    continue;
                }

                if (!ImageFileValidator.LooksLikeImage(bytes))
                {
                    _log?.Invoke($"网络壁纸拒收：{plan.FileName}（内容不是有效图片）");
                    continue;
                }

                return bytes;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _log?.Invoke($"网络壁纸下载失败 {plan.FileName}：{ex.Message}");
            }
        }

        return null;
    }

    private static void AddCredit(List<string> credits, string? credit)
    {
        if (!string.IsNullOrWhiteSpace(credit) && !credits.Contains(credit))
        {
            credits.Add(credit);
        }
    }

    private static DateTime SafeLastWriteUtc(string dir)
    {
        try
        {
            return Directory.GetLastWriteTimeUtc(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    /// <summary>删掉过期的 .tmp 半成品（不老的不动 —— 可能正在写）。</summary>
    private static void TryDeleteStaleTemp(string file)
    {
        try
        {
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(1))
            {
                File.Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 半成品删不掉不影响使用，下轮再试。
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 文件被占用（正被壁纸层读）：下轮刷新再清。
        }
    }

    private NetworkWallpaperResult Fail(string directory, string error, int count)
    {
        _log?.Invoke($"网络壁纸刷新失败：{error}");
        return new NetworkWallpaperResult(false, directory, count, Array.Empty<string>(), error);
    }
}
