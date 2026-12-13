using ScreenMate.Content;
using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// 壁纸配置的设置映射（<see cref="WallpaperOptions.FromSettings" />）：
/// 一个字段都不能漏 —— 映射写错 = 壁纸行为悄悄不对。
/// </summary>
public class WallpaperOptionsTests
{
    [Fact]
    public void FromSettings_MapsAllFields()
    {
        var settings = new AppSettings
        {
            WallpaperPath = @"C:\walls\folder",
            WallpaperIntervalSeconds = 123,
            WallpaperOrder = WallpaperOrder.Random,
            WallpaperFit = WallpaperFit.Contain,
        };

        var options = WallpaperOptions.FromSettings(settings);

        Assert.Equal(@"C:\walls\folder", options.Path);
        Assert.Equal(123, options.IntervalSeconds);
        Assert.Equal(WallpaperOrder.Random, options.Order);
        Assert.Equal(WallpaperFit.Contain, options.Fit);
    }

    [Fact]
    public void FromSettings_DefaultsMatchEmptyShape()
    {
        var options = WallpaperOptions.FromSettings(new AppSettings());

        Assert.Equal(string.Empty, options.Path);
        Assert.Equal(WallpaperOptions.Empty.Order, options.Order);
        Assert.Equal(WallpaperOptions.Empty.Fit, options.Fit);
    }
}
