using ScreenMate.Content;
using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// <see cref="NetworkWallpaperCache" />：刷新语义（幂等、断网保留旧缓存、换天清理旧图）。
/// 用假取数，不碰真网。
/// </summary>
public class NetworkWallpaperCacheTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "sm-netwall-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败无所谓。
        }
    }

    private sealed class FakeFetcher : INetworkFetcher
    {
        private readonly Dictionary<string, byte[]> _pages = new();
        private readonly HashSet<string> _failures = new();

        public int Requests { get; private set; }

        public void Set(string url, byte[] bytes) => _pages[url] = bytes;

        public void SetText(string url, string text) => _pages[url] = System.Text.Encoding.UTF8.GetBytes(text);

        public void Fail(string url) => _failures.Add(url);

        public Task<byte[]> GetAsync(string url, CancellationToken cancellationToken = default)
        {
            Requests++;
            if (_failures.Contains(url) || !_pages.TryGetValue(url, out var bytes))
            {
                throw new HttpRequestException($"404 {url}");
            }

            return Task.FromResult(bytes);
        }
    }

    private static FakeFetcher PicsumFetcher()
    {
        var fetcher = new FakeFetcher();
        var today = new DateTime(2026, 12, 12);
        foreach (var plan in NetworkWallpaperSources.PlanPicsum(today))
        {
            fetcher.Set(plan.Url, new byte[] { 1, 2, 3 });
        }

        return fetcher;
    }

    [Fact]
    public async Task Refresh_DownloadsPlansIntoCacheDirectory()
    {
        var fetcher = PicsumFetcher();
        var cache = new NetworkWallpaperCache(_root, fetcher);

        var result = await cache.RefreshAsync(WallpaperNetworkSource.PicsumRandom, new DateTime(2026, 12, 12));

        Assert.True(result.Success);
        Assert.Equal(NetworkWallpaperSources.PicsumCount, result.Count);
        Assert.Equal(
            NetworkWallpaperSources.PicsumCount,
            Directory.GetFiles(result.Directory).Length);
    }

    [Fact]
    public async Task Refresh_IsIdempotent_SecondRunDoesNotRedownload()
    {
        var fetcher = PicsumFetcher();
        var cache = new NetworkWallpaperCache(_root, fetcher);
        var today = new DateTime(2026, 12, 12);

        await cache.RefreshAsync(WallpaperNetworkSource.PicsumRandom, today);
        var requestsAfterFirst = fetcher.Requests;

        var second = await cache.RefreshAsync(WallpaperNetworkSource.PicsumRandom, today);

        Assert.True(second.Success);
        Assert.Equal(requestsAfterFirst, fetcher.Requests); // 一张都没重拉。
    }

    [Fact]
    public async Task Refresh_NextDayReplacesOldImages()
    {
        var cache = new NetworkWallpaperCache(_root, PicsumFetcher());
        var first = await cache.RefreshAsync(WallpaperNetworkSource.PicsumRandom, new DateTime(2026, 12, 12));
        Assert.True(first.Success);

        // 换天（种子变化 → 全是新文件名）：拿到新图后旧图要被清掉。
        var nextDayFetcher = PicsumFetcher();
        foreach (var plan in NetworkWallpaperSources.PlanPicsum(new DateTime(2026, 12, 13)))
        {
            nextDayFetcher.Set(plan.Url, new byte[] { 9 });
        }

        var cache2 = new NetworkWallpaperCache(_root, nextDayFetcher);
        var second = await cache2.RefreshAsync(WallpaperNetworkSource.PicsumRandom, new DateTime(2026, 12, 13));

        Assert.True(second.Success);
        var names = Directory.GetFiles(second.Directory).Select(Path.GetFileName).ToList();
        Assert.All(names, n => Assert.Contains("20261213", n!, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Refresh_FailureKeepsExistingCache()
    {
        var cache = new NetworkWallpaperCache(_root, PicsumFetcher());
        var today = new DateTime(2026, 12, 12);
        var first = await cache.RefreshAsync(WallpaperNetworkSource.PicsumRandom, today);
        Assert.True(first.Success);

        // 换天 + 断网：新图全部拉不到 → Success=false，且**旧缓存不能被清掉**（壁纸不消失）。
        var deadFetcher = new FakeFetcher();
        var cache2 = new NetworkWallpaperCache(_root, deadFetcher);
        var second = await cache2.RefreshAsync(WallpaperNetworkSource.PicsumRandom, new DateTime(2026, 12, 13));

        Assert.False(second.Success);
        Assert.NotNull(second.Error);
        Assert.Equal(
            NetworkWallpaperSources.PicsumCount,
            Directory.GetFiles(second.Directory).Length);
    }

    [Fact]
    public async Task Refresh_ParsesIndexJsonForBing()
    {
        var fetcher = new FakeFetcher();
        fetcher.SetText(NetworkWallpaperSources.BingIndexUrl, """
            {"images":[{"startdate":"20261212","url":"/th?id=OHR.A_1920x1080.jpg&pid=hp","copyright":"(© X)"}]}
            """);
        fetcher.Set(
            "https://www.bing.com/th?id=OHR.A_1920x1080.jpg&pid=hp",
            new byte[] { 1 });

        var cache = new NetworkWallpaperCache(_root, fetcher);
        var result = await cache.RefreshAsync(WallpaperNetworkSource.BingDaily, DateTime.Today);

        Assert.True(result.Success);
        Assert.Equal(1, result.Count);
        Assert.Contains("(© X)", result.Credits);
        Assert.True(File.Exists(Path.Combine(result.Directory, "bing-20261212.jpg")));
    }

    [Fact]
    public async Task Refresh_DeletesStaleTempFilesButKeepsFreshOnes()
    {
        // .tmp 半成品（断电 / 取消留下的）旧逻辑永久跳过 → 残留；现在超过 1 天的清掉，
        // 新的不动（可能正在写）。
        var fetcher = PicsumFetcher();
        var cache = new NetworkWallpaperCache(_root, fetcher);
        var today = new DateTime(2026, 12, 12);

        var dir = cache.DirectoryFor(WallpaperNetworkSource.PicsumRandom);
        Directory.CreateDirectory(dir);
        var stale = Path.Combine(dir, "stale.tmp");
        var fresh = Path.Combine(dir, "fresh.tmp");
        await File.WriteAllTextAsync(stale, "half");
        await File.WriteAllTextAsync(fresh, "writing");
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow - TimeSpan.FromDays(2));

        var result = await cache.RefreshAsync(WallpaperNetworkSource.PicsumRandom, today);

        Assert.True(result.Success);
        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(fresh));
    }

    [Fact]
    public void ClearExcept_RemovesAllSourcesExceptTheKeptOne()
    {
        var cache = new NetworkWallpaperCache(_root, new FakeFetcher());
        var bing = cache.DirectoryFor(WallpaperNetworkSource.BingDaily);
        var picsum = cache.DirectoryFor(WallpaperNetworkSource.PicsumRandom);
        Directory.CreateDirectory(bing);
        Directory.CreateDirectory(picsum);
        File.WriteAllText(Path.Combine(bing, "keep.jpg"), "x");
        File.WriteAllText(Path.Combine(picsum, "gone.jpg"), "x");

        cache.ClearExcept(WallpaperNetworkSource.BingDaily);

        Assert.True(File.Exists(Path.Combine(bing, "keep.jpg")));
        Assert.False(Directory.Exists(picsum));

        // None = 全清（关掉网络壁纸时的行为）。
        cache.ClearExcept(null);
        Assert.False(Directory.Exists(bing));
    }
}
