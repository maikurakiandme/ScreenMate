using ScreenMate.Content;
using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// 壁纸素材目录（<see cref="WallpaperCatalog" />）。
/// 2026-12-12 起**只有图片**（视频 / 网页壁纸已按用户要求删除）——
/// 这些用例同时盯住「非图片一律忽略」，防止旧路径悄悄复活。
/// </summary>
public class WallpaperCatalogTests
{
    private static string CreateTempDir(params string[] files)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"screenmate-wall-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        foreach (var file in files)
        {
            File.WriteAllBytes(Path.Combine(dir, file), new byte[] { 1, 2, 3 });
        }

        return dir;
    }

    [Fact]
    public void EmptyPath_YieldsNoWallpaper()
    {
        var catalog = new WallpaperCatalog(WallpaperOptions.Empty);

        Assert.Equal(WallpaperKind.None, catalog.Kind);
        Assert.False(catalog.HasItems);
        Assert.Null(catalog.Advance());
    }

    [Fact]
    public void MissingPath_YieldsNoWallpaper()
    {
        var catalog = new WallpaperCatalog(
            new WallpaperOptions(@"Z:\不存在的路径\图片", 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

        Assert.Equal(WallpaperKind.None, catalog.Kind);
        Assert.False(catalog.HasItems);
    }

    [Fact]
    public void SingleFile_YieldsOneImage()
    {
        var dir = CreateTempDir("a.png");
        try
        {
            var file = Path.Combine(dir, "a.png");
            var catalog = new WallpaperCatalog(
                new WallpaperOptions(file, 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

            Assert.Equal(WallpaperKind.Image, catalog.Kind);
            Assert.True(catalog.HasItems);
            Assert.Equal(WallpaperKind.Image, catalog.Advance()!.Kind);
            Assert.Equal(file, catalog.Advance()!.Path);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SingleVideoFile_IsIgnored()
    {
        // 视频壁纸已删（2026-12-12）：选到视频文件 = 没有可用壁纸，不再当视频播。
        var dir = CreateTempDir("clip.mp4");
        try
        {
            var file = Path.Combine(dir, "clip.mp4");
            var catalog = new WallpaperCatalog(
                new WallpaperOptions(file, 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

            Assert.Equal(WallpaperKind.None, catalog.Kind);
            Assert.False(catalog.HasItems);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Folder_PicksImagesOnly_IgnoresOtherFiles_AndCyclesInOrder()
    {
        var dir = CreateTempDir("1.png", "2.jpg", "3.mp4", "4.txt");
        try
        {
            var catalog = new WallpaperCatalog(
                new WallpaperOptions(dir, 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

            Assert.Equal(WallpaperKind.Folder, catalog.Kind);
            Assert.Equal(2, catalog.Items.Count);
            Assert.All(catalog.Items, i => Assert.Equal(WallpaperKind.Image, i.Kind));

            var first = catalog.Advance();
            var second = catalog.Advance();
            var third = catalog.Advance();
            var fourth = catalog.Advance();

            Assert.NotEqual(first!.Path, second!.Path);
            Assert.Equal(first.Path, third!.Path);
            Assert.Equal(second.Path, fourth!.Path);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void RandomOrder_DoesNotRepeatTheSameImageTwice()
    {
        var dir = CreateTempDir("1.png", "2.png", "3.png", "4.png");
        try
        {
            var catalog = new WallpaperCatalog(
                new WallpaperOptions(dir, 30, WallpaperOrder.Random, WallpaperFit.Cover));

            var first = catalog.Advance();
            var second = catalog.Advance();

            Assert.NotEqual(first!.Path, second!.Path);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Url_IsNotWallpaper()
    {
        // 网页壁纸已删（2026-12-12）：http(s) 地址不再是壁纸来源。
        var catalog = new WallpaperCatalog(
            new WallpaperOptions("https://example.com/wallpaper", 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

        Assert.Equal(WallpaperKind.None, catalog.Kind);
        Assert.Empty(catalog.Items);
    }

    [Fact]
    public void LocalHtmlFile_IsIgnored()
    {
        var dir = CreateTempDir("wall.html");
        try
        {
            var file = Path.Combine(dir, "wall.html");
            var catalog = new WallpaperCatalog(
                new WallpaperOptions(file, 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

            Assert.Equal(WallpaperKind.None, catalog.Kind);
            Assert.Empty(catalog.Items);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Summary_文件夹_只数图片()
    {
        var dir = CreateTempDir("a.png", "b.jpg", "c.mp4", "d.html", "e.txt");
        try
        {
            var catalog = new WallpaperCatalog(
                new WallpaperOptions(dir, 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

            var summary = catalog.Summary();

            Assert.Equal(WallpaperKind.Folder, summary.Kind);
            Assert.Equal(2, summary.Total);
            Assert.Equal(2, summary.Images);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Summary_路径不存在_无素材()
    {
        var catalog = new WallpaperCatalog(
            new WallpaperOptions(@"Z:\不存在的路径\图片", 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

        var summary = catalog.Summary();

        Assert.Equal(WallpaperKind.None, summary.Kind);
        Assert.Equal(0, summary.Total);
        Assert.Equal(0, summary.Images);
    }
}
