using ScreenMate.Content;

namespace ScreenMate.Tests;

/// <summary>
/// <see cref="WallpaperPathResolver" />：壁纸虚拟主机的路径解析（只允许顶层文件、拒绝越界、MIME）。
/// </summary>
public class WallpaperPathResolverTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "sm-wallpath-" + Guid.NewGuid().ToString("N"));

    public WallpaperPathResolverTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllBytes(Path.Combine(_root, "sun rise.jpg"), new byte[] { 1, 2, 3 });
        File.WriteAllBytes(Path.Combine(_root, "pic.webp"), new byte[] { 1, 2, 3 });
        Directory.CreateDirectory(Path.Combine(_root, "sub"));
        File.WriteAllBytes(Path.Combine(_root, "sub", "x.jpg"), new byte[] { 1, 2, 3 });
    }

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

    [Fact]
    public void TryResolve_DecodesUrlAndReturnsMime()
    {
        Assert.True(WallpaperPathResolver.TryResolve(_root, "/sun%20rise.jpg", out var full, out var mime));
        Assert.Equal(Path.Combine(_root, "sun rise.jpg"), full);
        Assert.Equal("image/jpeg", mime);

        Assert.True(WallpaperPathResolver.TryResolve(_root, "/pic.webp", out _, out var webpMime));
        Assert.Equal("image/webp", webpMime);
    }

    [Fact]
    public void TryResolve_RejectsTraversalSubdirectoriesAndMissingFiles()
    {
        Assert.False(WallpaperPathResolver.TryResolve(_root, "/../secret.jpg", out _, out _));
        Assert.False(WallpaperPathResolver.TryResolve(_root, "/%2e%2e%2fsecret.jpg", out _, out _));
        Assert.False(WallpaperPathResolver.TryResolve(_root, "/sub/x.jpg", out _, out _));
        Assert.False(WallpaperPathResolver.TryResolve(_root, "/sub%2fx.jpg", out _, out _));
        Assert.False(WallpaperPathResolver.TryResolve(_root, "/missing.jpg", out _, out _));
        Assert.False(WallpaperPathResolver.TryResolve(null, "/pic.webp", out _, out _));
        Assert.False(WallpaperPathResolver.TryResolve(_root, "", out _, out _));
    }

    [Fact]
    public void MimeFor_CoversCommonWallpaperTypes()
    {
        Assert.Equal("image/png", WallpaperPathResolver.MimeFor("A.PNG"));
        Assert.Equal("image/gif", WallpaperPathResolver.MimeFor("a.gif"));
        Assert.Equal("image/bmp", WallpaperPathResolver.MimeFor("a.bmp"));
        Assert.Equal("application/octet-stream", WallpaperPathResolver.MimeFor("a.bin"));
    }
}
