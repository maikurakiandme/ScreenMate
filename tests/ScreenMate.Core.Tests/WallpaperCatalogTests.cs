using ScreenMate.Content;
using ScreenMate.Core.Settings;

namespace ScreenMate.Core.Tests;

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
    public void SingleVideoFile_YieldsVideoKind()
    {
        var dir = CreateTempDir("clip.mp4");
        try
        {
            var file = Path.Combine(dir, "clip.mp4");
            var catalog = new WallpaperCatalog(
                new WallpaperOptions(file, 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

            Assert.Equal(WallpaperKind.Video, catalog.Kind);
            var item = catalog.Advance();
            Assert.NotNull(item);
            Assert.Equal(WallpaperKind.Video, item!.Kind);
            Assert.Equal(file, item.Path);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Folder_PicksImagesAndVideos_IgnoresOtherFiles_AndCyclesInOrder()
    {
        var dir = CreateTempDir("1.png", "2.jpg", "3.mp4", "4.txt");
        try
        {
            var catalog = new WallpaperCatalog(
                new WallpaperOptions(dir, 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

            Assert.Equal(WallpaperKind.Folder, catalog.Kind);
            Assert.Equal(3, catalog.Items.Count);
            Assert.Contains(catalog.Items, i => i.Kind == WallpaperKind.Video);
            Assert.Contains(catalog.Items, i => i.Kind == WallpaperKind.Image);

            var first = catalog.Advance();
            var second = catalog.Advance();
            var third = catalog.Advance();
            var fourth = catalog.Advance();

            Assert.NotEqual(first!.Path, second!.Path);
            Assert.Equal(first.Path, fourth!.Path);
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

    // ---- 网页壁纸（docs/design/06-web-wallpaper.md）----

    [Fact]
    public void Url_YieldsSingleWebItem()
    {
        var catalog = new WallpaperCatalog(
            new WallpaperOptions("https://example.com/wallpaper", 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

        Assert.Equal(WallpaperKind.Web, catalog.Kind);
        Assert.Equal(string.Empty, catalog.RootFolder);
        var item = Assert.Single(catalog.Items);
        Assert.Equal("https://example.com/wallpaper", item.Path);
        Assert.Equal(WallpaperKind.Web, item.Kind);
    }

    [Fact]
    public void Url_MultipleWhitespaceSeparated_RotatesInOrder()
    {
        var catalog = new WallpaperCatalog(
            new WallpaperOptions(
                "https://a.example/1  https://b.example/2\nhttps://c.example/3",
                30,
                WallpaperOrder.Sequential,
                WallpaperFit.Cover));

        Assert.Equal(WallpaperKind.Web, catalog.Kind);
        Assert.Equal(3, catalog.Items.Count);
        Assert.Equal("https://a.example/1", catalog.Advance()!.Path);
        Assert.Equal("https://b.example/2", catalog.Advance()!.Path);
        Assert.Equal("https://c.example/3", catalog.Advance()!.Path);
        Assert.Equal("https://a.example/1", catalog.Advance()!.Path); // 循环
    }

    [Fact]
    public void Url_FiltersNonUrlTokens()
    {
        var catalog = new WallpaperCatalog(
            new WallpaperOptions("https://a.example/1 garbage https://b.example/2", 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

        Assert.Equal(2, catalog.Items.Count);
        Assert.All(catalog.Items, i => Assert.Equal(WallpaperKind.Web, i.Kind));
    }

    [Fact]
    public void LocalHtmlFile_YieldsWebItem()
    {
        var dir = CreateTempDir("wall.html");
        try
        {
            var file = Path.Combine(dir, "wall.html");
            var catalog = new WallpaperCatalog(
                new WallpaperOptions(file, 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

            Assert.Equal(WallpaperKind.Web, catalog.Kind);
            var item = Assert.Single(catalog.Items);
            Assert.Equal(WallpaperKind.Web, item.Kind);
            Assert.Equal(dir, catalog.RootFolder);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Folder_IncludesHtmlPages()
    {
        var dir = CreateTempDir("a.png", "b.html", "c.mp4");
        try
        {
            var catalog = new WallpaperCatalog(
                new WallpaperOptions(dir, 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

            Assert.Equal(WallpaperKind.Folder, catalog.Kind);
            Assert.Contains(catalog.Items, i => i.Kind == WallpaperKind.Web);
            Assert.Contains(catalog.Items, i => i.Kind == WallpaperKind.Image);
            Assert.Contains(catalog.Items, i => i.Kind == WallpaperKind.Video);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Summary_文件夹_按类型分别计数()
    {
        var dir = CreateTempDir("a.png", "b.jpg", "c.mp4", "d.html", "e.txt");
        try
        {
            var catalog = new WallpaperCatalog(
                new WallpaperOptions(dir, 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

            var summary = catalog.Summary();

            Assert.Equal(WallpaperKind.Folder, summary.Kind);
            Assert.Equal(4, summary.Total);
            Assert.Equal(2, summary.Images);
            Assert.Equal(1, summary.Videos);
            Assert.Equal(1, summary.Webs);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Summary_网页壁纸_地址数与素材数一致()
    {
        var catalog = new WallpaperCatalog(
            new WallpaperOptions("https://a.example/ https://b.example/", 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

        var summary = catalog.Summary();

        Assert.Equal(WallpaperKind.Web, summary.Kind);
        Assert.Equal(2, summary.Total);
        Assert.Equal(2, summary.Webs);
        Assert.Equal(0, summary.Images);
    }

    [Fact]
    public void Summary_路径不存在_无素材()
    {
        var catalog = new WallpaperCatalog(
            new WallpaperOptions(@"Z:\不存在的路径\图片", 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

        var summary = catalog.Summary();

        Assert.Equal(WallpaperKind.None, summary.Kind);
        Assert.Equal(0, summary.Total);
    }
}
