using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// 轮播间隔的预设 / 自定义换算（<see cref="WallpaperInterval" />）：
/// 换算、范围夹取、人话格式化 —— 界面只做「读控件 → 调它 → 回填控件」。
/// </summary>
public sealed class WallpaperIntervalTests
{
    [Fact]
    public void PresetsAreUniqueAndStayInRange()
    {
        var seconds = WallpaperInterval.Presets.Select(p => p.Seconds).ToList();

        Assert.Equal(seconds.Count, seconds.Distinct().Count());
        foreach (var value in seconds)
        {
            Assert.InRange(value, WallpaperInterval.MinSeconds, WallpaperInterval.MaxSeconds);
        }
    }

    [Theory]
    [InlineData("30", WallpaperIntervalUnit.Seconds, 30)]
    [InlineData("5", WallpaperIntervalUnit.Minutes, 300)]
    [InlineData("2", WallpaperIntervalUnit.Hours, 7200)]
    [InlineData(" 90 ", WallpaperIntervalUnit.Seconds, 90)]
    public void FromCustomConvertsUnits(string text, WallpaperIntervalUnit unit, int expected)
    {
        var ok = WallpaperInterval.FromCustom(text, unit, out var seconds, out var error);

        Assert.True(ok);
        Assert.Equal(expected, seconds);
        Assert.Null(error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("1.5")]
    public void FromCustomRejectsNonPositiveIntegers(string? text)
    {
        var ok = WallpaperInterval.FromCustom(text, WallpaperIntervalUnit.Seconds, out _, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
    }

    [Fact]
    public void FromCustomClampsOutOfRangeAndSaysSo()
    {
        // 太短 → 夹到下限；太长（防 int 溢出也在这里夹）→ 夹到上限；两种都要给说明。
        var shortOk = WallpaperInterval.FromCustom("1", WallpaperIntervalUnit.Seconds, out var clampedLow, out var lowError);
        Assert.True(shortOk);
        Assert.Equal(WallpaperInterval.MinSeconds, clampedLow);
        Assert.NotNull(lowError);

        var longOk = WallpaperInterval.FromCustom("99999", WallpaperIntervalUnit.Hours, out var clampedHigh, out var highError);
        Assert.True(longOk);
        Assert.Equal(WallpaperInterval.MaxSeconds, clampedHigh);
        Assert.NotNull(highError);
    }

    [Theory]
    [InlineData(10, "10 秒")]
    [InlineData(300, "5 分钟")]
    [InlineData(3600, "1 小时")]
    [InlineData(5400, "1 小时 30 分钟")]
    [InlineData(90, "1 分钟 30 秒")]
    [InlineData(7, "7 秒")]
    public void FormatUsesHumanUnits(int seconds, string expected)
    {
        Assert.Equal(expected, WallpaperInterval.Format(seconds));
    }

    [Fact]
    public void BestUnitPicksLargestExactUnit()
    {
        Assert.Equal((2, WallpaperIntervalUnit.Hours), WallpaperInterval.BestUnit(7200));
        Assert.Equal((90, WallpaperIntervalUnit.Minutes), WallpaperInterval.BestUnit(5400));
        Assert.Equal((45, WallpaperIntervalUnit.Seconds), WallpaperInterval.BestUnit(45));
    }

    [Fact]
    public void RoundTripCustomInputStaysStable()
    {
        // 界面链路：存的秒 → 种子填进输入框 → 再换算回来，必须一致。
        foreach (var (_, preset) in WallpaperInterval.Presets)
        {
            var (value, unit) = WallpaperInterval.BestUnit(preset);
            var ok = WallpaperInterval.FromCustom(value.ToString(), unit, out var seconds, out var error);

            Assert.True(ok);
            Assert.Null(error);
            Assert.Equal(preset, seconds);
        }
    }
}
