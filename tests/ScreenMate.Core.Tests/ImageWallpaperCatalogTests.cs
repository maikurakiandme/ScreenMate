using ScreenMate.Content;
using ScreenMate.Core.Settings;

namespace ScreenMate.Core.Tests;

public class ImageWallpaperCatalogTests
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
        var catalog = new ImageWallpaperCatalog(WallpaperOptions.Empty);

        Assert.Equal(WallpaperKind.None, catalog.Kind);
        Assert.False(catalog.HasImages);
        Assert.Null(catalog.Advance());
    }

    [Fact]
    public void MissingPath_YieldsNoWallpaper()
    {
        var catalog = new ImageWallpaperCatalog(
            new WallpaperOptions(@"Z:\不存在的路径\图片", 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

        Assert.Equal(WallpaperKind.None, catalog.Kind);
        Assert.False(catalog.HasImages);
    }

    [Fact]
    public void SingleFile_YieldsOneImage()
    {
        var dir = CreateTempDir("a.png");
        try
        {
            var file = Path.Combine(dir, "a.png");
            var catalog = new ImageWallpaperCatalog(
                new WallpaperOptions(file, 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

            Assert.Equal(WallpaperKind.Image, catalog.Kind);
            Assert.True(catalog.HasImages);
            Assert.Equal(file, catalog.Advance());
            Assert.Equal(file, catalog.Advance());
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Folder_OnlyPicksImageFiles_AndCyclesInOrder()
    {
        var dir = CreateTempDir("1.png", "2.jpg", "3.txt");
        try
        {
            var catalog = new ImageWallpaperCatalog(
                new WallpaperOptions(dir, 30, WallpaperOrder.Sequential, WallpaperFit.Cover));

            Assert.Equal(WallpaperKind.Folder, catalog.Kind);
            Assert.Equal(2, catalog.Files.Count);

            var first = catalog.Advance();
            var second = catalog.Advance();
            var third = catalog.Advance();

            Assert.NotEqual(first, second);
            Assert.Equal(first, third);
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
            var catalog = new ImageWallpaperCatalog(
                new WallpaperOptions(dir, 30, WallpaperOrder.Random, WallpaperFit.Cover));

            var first = catalog.Advance();
            var second = catalog.Advance();

            Assert.NotEqual(first, second);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
