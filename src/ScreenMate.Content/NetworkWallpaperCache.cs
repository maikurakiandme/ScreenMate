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
/// <param name="Success">是否成功（至少有一张可用图）。</param>
/// <param name="Directory">缓存目录（可直接交给壁纸轮播当「文件夹」用）。</param>
/// <param name="Count">可用图片数。</param>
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
/// <para><b>架构</b>：下载到本地缓存 → 复用现有「文件夹轮播」管线（<c>WallpaperHost</c> 零改动）。
/// 刷新是幂等的：文件名按日期/图片 id 命名，已存在的不重复下载；不在当前计划里的旧文件清掉
/// （换天后旧图自动被替换）。</para>
///
/// <para>取数走 <see cref="INetworkFetcher" />（生产 = HttpClient），刷新逻辑不碰真网也能单测。</para>
/// </summary>
public sealed class NetworkWallpaperCache
{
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
        => Path.Combine(_cacheRoot, source.ToString().ToLowerInvariant());

    /// <summary>
    /// 刷新某来源：拉清单（如需）→ 下载缺的图 → 清掉不在计划里的旧图。
    /// 失败不抛（返回 Success=false），已有的旧缓存原样保留（断网时壁纸不消失）。
    /// </summary>
    /// <param name="source">来源。</param>
    /// <param name="today">「今天」（Picsum 种子日期；测试可注入）。</param>
    /// <param name="cancellationToken">取消。</param>
    public async Task<NetworkWallpaperResult> RefreshAsync(
        WallpaperNetworkSource source,
        DateTime today,
        CancellationToken cancellationToken = default)
    {
        var directory = DirectoryFor(source);
        try
        {
            string? indexJson = null;
            var indexUrl = NetworkWallpaperSources.IndexUrlFor(source);
            if (indexUrl is not null)
            {
                indexJson = Encoding.UTF8.GetString(await _fetcher.GetAsync(indexUrl, cancellationToken));
            }

            var plans = NetworkWallpaperSources.Plan(source, indexJson, today);
            if (plans.Count == 0)
            {
                return Fail(directory, "来源没返回可用图片。");
            }

            Directory.CreateDirectory(directory);

            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var credits = new List<string>();
            var downloaded = 0;
            foreach (var plan in plans)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var path = Path.Combine(directory, plan.FileName);
                keep.Add(plan.FileName);

                // 已下载过（文件名带日期/图片 id，就是缓存键）→ 不重复拉。
                if (File.Exists(path) && new FileInfo(path).Length > 0)
                {
                    downloaded++;
                    AddCredit(credits, plan.Credit);
                    continue;
                }

                var bytes = await _fetcher.GetAsync(plan.Url, cancellationToken);
                if (bytes.Length == 0)
                {
                    continue;
                }

                // 先写临时文件再移入：中途断电/取消不会留下半张图（半张图会让壁纸解码失败）。
                var temp = path + ".tmp";
                await File.WriteAllBytesAsync(temp, bytes, cancellationToken);
                File.Move(temp, path, overwrite: true);
                downloaded++;
                AddCredit(credits, plan.Credit);
                _log?.Invoke($"网络壁纸下载：{plan.FileName}（{bytes.Length / 1024} KB）");
            }

            // 清理不在当前计划里的旧图（换天后昨天的缓存不该再轮播）。
            // **只在本轮真的拿到了新图之后才清**：换天 + 断网时若先清后判，旧图没了、新图又没到 →
            // 壁纸直接消失（与「断网保留旧缓存」矛盾）。
            if (downloaded > 0)
            {
                foreach (var file in Directory.EnumerateFiles(directory))
                {
                    var name = Path.GetFileName(file);
                    if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    {
                        // 半成品（断电 / 取消留下的）：旧清理逻辑把它永久跳过 → 会残留；
                        // 超过 1 天的清掉（正在写的 .tmp 只活几秒，1 天阈值绝对安全）。
                        TryDeleteStaleTemp(file);
                        continue;
                    }

                    if (!keep.Contains(name))
                    {
                        try
                        {
                            File.Delete(file);
                        }
                        catch (IOException)
                        {
                            // 文件被占用（正被壁纸层读）：下轮刷新再清。
                        }
                    }
                }
            }

            if (downloaded == 0)
            {
                return Fail(directory, "图片都没下载成功（网络不通？）。");
            }

            return new NetworkWallpaperResult(true, directory, downloaded, credits, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Fail(directory, ex.Message);
        }
    }

    private static void AddCredit(List<string> credits, string? credit)
    {
        if (!string.IsNullOrWhiteSpace(credit) && !credits.Contains(credit))
        {
            credits.Add(credit);
        }
    }

    /// <summary>
    /// 清掉「不再使用」的缓存目录：只留 <paramref name="keep" /> 一个来源（null = 全清）。
    /// 换来源 / 关网络壁纸时调 —— 闲置缓存不许累积；当前来源的目录<b>不动</b>（断网还能看旧图）。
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

            var keepDir = keep is { } source ? Path.GetFullPath(DirectoryFor(source)) : null;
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
                    // 正被壁纸层占用 / 权限不足：下次换来源时再清，不影响使用。
                    _log?.Invoke($"网络壁纸缓存清理跳过 {dir}：{ex.Message}");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Invoke($"网络壁纸缓存清理失败（下次再试）：{ex.Message}");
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

    private NetworkWallpaperResult Fail(string directory, string error)
    {
        _log?.Invoke($"网络壁纸刷新失败：{error}");
        return new NetworkWallpaperResult(false, directory, 0, Array.Empty<string>(), error);
    }
}
