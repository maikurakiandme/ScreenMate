using ScreenMate.Content;
using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// <see cref="NetworkWallpaperCache" />：刷新语义（校验、幂等、失败保留旧缓存、够数才清旧、兜底目录）。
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

        public List<string> RequestedUrls { get; } = new();

        public void Set(string url, byte[] bytes) => _pages[url] = bytes;

        public void SetText(string url, string text) => _pages[url] = System.Text.Encoding.UTF8.GetBytes(text);

        public void Fail(string url) => _failures.Add(url);

        public Task<byte[]> GetAsync(string url, CancellationToken cancellationToken = default)
        {
            Requests++;
            RequestedUrls.Add(url);
            if (_failures.Contains(url) || !_pages.TryGetValue(url, out var bytes))
            {
                throw new HttpRequestException($"404 {url}");
            }

            return Task.FromResult(bytes);
        }
    }

    private static byte[] JpegBytes(int length = 2048)
    {
        var bytes = new byte[length];
        Array.Fill(bytes, (byte)0xAB);
        bytes[0] = 0xFF;
        bytes[1] = 0xD8;
        bytes[2] = 0xFF;
        bytes[^2] = 0xFF;
        bytes[^1] = 0xD9;
        return bytes;
    }

    private static string BirdPaperJson(int startId, int count = 8)
    {
        var items = new List<string>();
        for (var i = 0; i < count; i++)
        {
            var id = startId + i;
            items.Add($$"""{"id":"{{id}}","author":"甲","category":"风景大片","tag":"山峰","url":"http://cdn-hsyq-static.shanhutech.cn/bizhi/{{id}}.jpg"}""");
        }

        return "{\"errno\":0,\"data\":{\"list\":[" + string.Join(",", items) + "]}}";
    }

    private static FakeFetcher BirdPaperFetcher(
        int startId,
        byte[]? bytes = null,
        int count = 8,
        DateTime? date = null)
    {
        var fetcher = new FakeFetcher();
        fetcher.SetText(
            NetworkWallpaperSources.IndexUrlFor(
                WallpaperNetworkSource.BirdPaperScenery,
                date ?? new DateTime(2026, 12, 18))!,
            BirdPaperJson(startId, count));
        for (var i = 0; i < count; i++)
        {
            var id = startId + i;
            fetcher.Set($"https://cdn-hsyq-static.shanhutech.cn/bizhi/{id}.jpg", bytes ?? JpegBytes());
            fetcher.Set($"http://cdn-hsyq-static.shanhutech.cn/bizhi/{id}.jpg", bytes ?? JpegBytes());
        }

        return fetcher;
    }

    [Fact]
    public async Task Refresh_DownloadsValidPlansIntoCacheDirectory()
    {
        var fetcher = BirdPaperFetcher(1000);
        var cache = new NetworkWallpaperCache(_root, fetcher);

        var result = await cache.RefreshAsync(WallpaperNetworkSource.BirdPaperScenery, new DateTime(2026, 12, 18));

        Assert.True(result.Success);
        Assert.Equal(8, result.Count);
        Assert.Equal(8, Directory.GetFiles(result.Directory).Length);
        Assert.All(Directory.GetFiles(result.Directory), f => Assert.True(ImageFileValidator.IsValidImageFile(f)));
    }

    [Fact]
    public async Task Refresh_IsIdempotent_SecondRunDoesNotRedownloadImages()
    {
        var fetcher = BirdPaperFetcher(1000);
        var cache = new NetworkWallpaperCache(_root, fetcher);
        var today = new DateTime(2026, 12, 18);

        await cache.RefreshAsync(WallpaperNetworkSource.BirdPaperScenery, today);
        var imageRequestsAfterFirst = fetcher.RequestedUrls.Count(u => u.Contains("/bizhi/", StringComparison.Ordinal));

        var second = await cache.RefreshAsync(WallpaperNetworkSource.BirdPaperScenery, today);

        Assert.True(second.Success);
        Assert.Equal(imageRequestsAfterFirst, fetcher.RequestedUrls.Count(u => u.Contains("/bizhi/", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Refresh_NewBatchReplacesOldImagesWhenHealthy()
    {
        var cache = new NetworkWallpaperCache(_root, BirdPaperFetcher(1000));
        var first = await cache.RefreshAsync(WallpaperNetworkSource.BirdPaperScenery, new DateTime(2026, 12, 18));
        Assert.True(first.Success);

        var cache2 = new NetworkWallpaperCache(_root, BirdPaperFetcher(2000, date: new DateTime(2026, 12, 19)));
        var second = await cache2.RefreshAsync(WallpaperNetworkSource.BirdPaperScenery, new DateTime(2026, 12, 19));

        Assert.True(second.Success);
        var names = Directory.GetFiles(second.Directory).Select(Path.GetFileName).ToList();
        Assert.Equal(8, names.Count);
        Assert.All(names, n => Assert.StartsWith("bp-9-200", n));
    }

    [Fact]
    public async Task Refresh_FailureKeepsExistingCache()
    {
        var cache = new NetworkWallpaperCache(_root, BirdPaperFetcher(1000));
        var today = new DateTime(2026, 12, 18);
        var first = await cache.RefreshAsync(WallpaperNetworkSource.BirdPaperScenery, today);
        Assert.True(first.Success);

        // 换批 + 断网：新图全部拉不到 → Success=false，旧缓存不能被清掉（壁纸不消失）。
        var dead = new FakeFetcher();
        dead.SetText(NetworkWallpaperSources.IndexUrlFor(WallpaperNetworkSource.BirdPaperScenery, today)!, BirdPaperJson(3000));
        var cache2 = new NetworkWallpaperCache(_root, dead);
        var second = await cache2.RefreshAsync(WallpaperNetworkSource.BirdPaperScenery, today);

        Assert.False(second.Success);
        Assert.NotNull(second.Error);
        Assert.Equal(8, second.Count);
        Assert.Equal(8, Directory.GetFiles(second.Directory).Count(f => ImageFileValidator.IsValidImageFile(f)));
    }

    [Fact]
    public async Task Refresh_RejectsHtmlBlockPageAndKeepsOldCache()
    {
        var cache = new NetworkWallpaperCache(_root, BirdPaperFetcher(1000));
        var today = new DateTime(2026, 12, 18);
        var first = await cache.RefreshAsync(WallpaperNetworkSource.BirdPaperScenery, today);
        Assert.True(first.Success);

        // 运营商 / 代理返回 200 HTML 错误页（超过 1KB，但不是图片）：不能当壁纸收下，旧图也要留着。
        var html = System.Text.Encoding.UTF8.GetBytes("<html><body>" + new string('x', 4096) + "</body></html>");
        var htmlFetcher = new FakeFetcher();
        htmlFetcher.SetText(NetworkWallpaperSources.IndexUrlFor(WallpaperNetworkSource.BirdPaperScenery, today)!, BirdPaperJson(4000));
        for (var i = 0; i < 8; i++)
        {
            var id = 4000 + i;
            htmlFetcher.Set($"https://cdn-hsyq-static.shanhutech.cn/bizhi/{id}.jpg", html);
            htmlFetcher.Set($"http://cdn-hsyq-static.shanhutech.cn/bizhi/{id}.jpg", html);
        }

        var second = await new NetworkWallpaperCache(_root, htmlFetcher)
            .RefreshAsync(WallpaperNetworkSource.BirdPaperScenery, today);

        Assert.False(second.Success);
        var files = Directory.GetFiles(second.Directory).ToList();
        Assert.Equal(8, files.Count);
        Assert.All(files, f => Assert.True(ImageFileValidator.IsValidImageFile(f)));
        Assert.DoesNotContain(files, f => Path.GetFileName(f).Contains("4000"));
    }

    [Fact]
    public async Task Refresh_CorruptExistingCacheFileIsRedownloaded()
    {
        var today = new DateTime(2026, 12, 18);
        var fetcher = BirdPaperFetcher(1000);
        var cache = new NetworkWallpaperCache(_root, fetcher);
        var dir = cache.DirectoryFor(WallpaperNetworkSource.BirdPaperScenery);
        Directory.CreateDirectory(dir);

        // 磁盘上已有一个同名的坏文件（HTML 错误页）：必须删掉重下，不能按「存在即有效」跳过。
        var corrupt = System.Text.Encoding.UTF8.GetBytes("<html>" + new string('x', 4096) + "</html>");
        await File.WriteAllBytesAsync(Path.Combine(dir, "bp-9-1000.jpg"), corrupt);

        var result = await cache.RefreshAsync(WallpaperNetworkSource.BirdPaperScenery, today);

        Assert.True(result.Success);
        Assert.True(ImageFileValidator.IsValidImageFile(Path.Combine(dir, "bp-9-1000.jpg")));
        Assert.Contains("https://cdn-hsyq-static.shanhutech.cn/bizhi/1000.jpg", fetcher.RequestedUrls);
    }

    [Fact]
    public async Task Refresh_UsesFallbackUrlWhenPrimaryFails()
    {
        var fetcher = new FakeFetcher();
        var today = new DateTime(2026, 12, 18);
        fetcher.SetText(NetworkWallpaperSources.BingIndexUrl, """
            {"images":[{"startdate":"20261218","url":"/th?id=OHR.A_1920x1080.jpg",
             "urlbase":"/th?id=OHR.A","copyright":"某地 (© X)","title":"风景"}]}
            """);
        fetcher.Fail("https://cn.bing.com/th?id=OHR.A_UHD.jpg");
        fetcher.Set("https://cn.bing.com/th?id=OHR.A_1920x1080.jpg", JpegBytes());

        var cache = new NetworkWallpaperCache(_root, fetcher);
        var result = await cache.RefreshAsync(WallpaperNetworkSource.BingDaily, today);

        Assert.True(result.Success);
        Assert.True(File.Exists(Path.Combine(result.Directory, "bing-20261218.jpg")));
        Assert.Contains("https://cn.bing.com/th?id=OHR.A_1920x1080.jpg", fetcher.RequestedUrls);
    }

    [Fact]
    public async Task Refresh_ParsesIndexJsonForBing()
    {
        var fetcher = new FakeFetcher();
        fetcher.SetText(NetworkWallpaperSources.BingIndexUrl, """
            {"images":[{"startdate":"20261212","url":"/th?id=OHR.A_1920x1080.jpg&pid=hp",
             "urlbase":"/th?id=OHR.A","copyright":"(© X)"}]}
            """);
        fetcher.Set("https://cn.bing.com/th?id=OHR.A_UHD.jpg", JpegBytes());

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
        var today = new DateTime(2026, 12, 18);
        var cache = new NetworkWallpaperCache(_root, BirdPaperFetcher(1000));
        var dir = cache.DirectoryFor(WallpaperNetworkSource.BirdPaperScenery);
        Directory.CreateDirectory(dir);
        var stale = Path.Combine(dir, "stale.tmp");
        var fresh = Path.Combine(dir, "fresh.tmp");
        await File.WriteAllTextAsync(stale, "half");
        await File.WriteAllTextAsync(fresh, "writing");
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow - TimeSpan.FromDays(2));

        var result = await cache.RefreshAsync(WallpaperNetworkSource.BirdPaperScenery, today);

        Assert.True(result.Success);
        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(fresh));
    }

    [Fact]
    public async Task Refresh_RejectsTruncatedJpeg()
    {
        // 开头像 JPEG 但结尾没有 EOI（下载被截断）：不能收下，旧缓存保留。
        var truncated = JpegBytes();
        truncated[^2] = 0xAB;
        truncated[^1] = 0xAB;
        var fetcher = BirdPaperFetcher(5000, truncated);

        var cache = new NetworkWallpaperCache(_root, fetcher);
        var result = await cache.RefreshAsync(WallpaperNetworkSource.BirdPaperScenery, new DateTime(2026, 12, 18));

        Assert.False(result.Success);
        Assert.Equal(0, result.Count);
        Assert.Empty(Directory.GetFiles(cache.DirectoryFor(WallpaperNetworkSource.BirdPaperScenery)));
    }

    [Fact]
    public async Task FindUsableDirectory_ReturnsOtherSourceWithValidImages()
    {
        var cache = new NetworkWallpaperCache(_root, BirdPaperFetcher(1000));
        await cache.RefreshAsync(WallpaperNetworkSource.BirdPaperScenery, new DateTime(2026, 12, 18));

        var fallback = cache.FindUsableDirectory(WallpaperNetworkSource.BirdPaperFresh);

        Assert.NotNull(fallback);
        Assert.Equal(cache.DirectoryFor(WallpaperNetworkSource.BirdPaperScenery), fallback);
        Assert.Null(cache.FindUsableDirectory(WallpaperNetworkSource.BirdPaperScenery));
    }

    [Fact]
    public void ClearExcept_RemovesAllSourcesExceptTheKeptOne()
    {
        var cache = new NetworkWallpaperCache(_root, new FakeFetcher());
        var bing = cache.DirectoryFor(WallpaperNetworkSource.BingDaily);
        var scenery = cache.DirectoryFor(WallpaperNetworkSource.BirdPaperScenery);
        Directory.CreateDirectory(bing);
        Directory.CreateDirectory(scenery);
        File.WriteAllBytes(Path.Combine(bing, "keep.jpg"), JpegBytes());
        File.WriteAllBytes(Path.Combine(scenery, "gone.jpg"), JpegBytes());

        cache.ClearExcept(WallpaperNetworkSource.BingDaily);

        Assert.True(File.Exists(Path.Combine(bing, "keep.jpg")));
        Assert.False(Directory.Exists(scenery));

        // None = 全清（关掉网络壁纸时的行为）。
        cache.ClearExcept(null);
        Assert.False(Directory.Exists(bing));
    }
}
