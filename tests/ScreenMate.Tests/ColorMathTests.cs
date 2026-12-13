using ScreenMate.Core.Themes;

namespace ScreenMate.Tests;

/// <summary><see cref="ColorMath" />：选色器的 HSV ↔ RGB 换算（往返一致性 + 边界）。</summary>
public class ColorMathTests
{
    [Theory]
    [InlineData(255, 0, 0, 0.0)]      // 红
    [InlineData(0, 255, 0, 120.0)]    // 绿
    [InlineData(0, 0, 255, 240.0)]    // 蓝
    [InlineData(255, 255, 0, 60.0)]   // 黄
    [InlineData(0, 255, 255, 180.0)]  // 青
    [InlineData(255, 0, 255, 300.0)]  // 洋红
    public void RgbToHsv_PrimaryHues(byte r, byte g, byte b, double expectedH)
    {
        var (h, s, v) = ColorMath.RgbToHsv(new ThemeColor(r, g, b));

        Assert.Equal(expectedH, h, 0.01);
        Assert.Equal(1.0, s, 0.01);
        Assert.Equal(1.0, v, 0.01);
    }

    [Fact]
    public void RgbToHsv_GrayHasZeroSaturation()
    {
        var (_, s, v) = ColorMath.RgbToHsv(new ThemeColor(128, 128, 128));

        Assert.Equal(0, s, 0.01);
        Assert.Equal(128.0 / 255.0, v, 0.01);
    }

    [Fact]
    public void RgbToHsv_BlackIsZeroValue()
    {
        var (_, s, v) = ColorMath.RgbToHsv(ThemeColor.Black);

        Assert.Equal(0, s, 0.01);
        Assert.Equal(0, v, 0.01);
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(210, 0.73, 0.85)]
    [InlineData(45, 0.2, 0.9)]
    [InlineData(0, 0, 0)]
    [InlineData(359.9, 0.5, 0.5)]
    public void HsvToRgb_RoundTripIsIdempotentAtRgbLevel(double h, double s, double v)
    {
        // 8-bit 量化后 HSV 不是精确可逆的（h=45,s=0.2 会漂 0.65°；h=359.9 会回读 0）——
        // 选色器真正需要的性质是：RGB → HSV → RGB 不漂（幂等），不是色相无损。
        var rgb = ColorMath.HsvToRgb(h, s, v);
        var (h2, s2, v2) = ColorMath.RgbToHsv(rgb);
        var rgb2 = ColorMath.HsvToRgb(h2, s2, v2);

        Assert.Equal(rgb, rgb2);
    }

    [Theory]
    [InlineData(0, 1, 1, 0.0)]
    [InlineData(210, 0.73, 0.85, 210.0)]
    [InlineData(359.9, 0.5, 0.5, 359.9)]
    public void HsvToRgb_HueSurvivesRoundTripAtHighSaturation(double h, double s, double v, double expectedH)
    {
        var rgb = ColorMath.HsvToRgb(h, s, v);
        var (h2, _, _) = ColorMath.RgbToHsv(rgb);

        // 圆形距离（359.9° 与 0° 只差 0.1°）。
        var diff = Math.Abs(h2 - expectedH) % 360;
        diff = Math.Min(diff, 360 - diff);
        Assert.True(diff <= 1.0, $"色相漂移 {diff}°（{expectedH} → {h2}）");
    }

    [Fact]
    public void HsvToRgb_ClampsOutOfRangeInputs()
    {
        var rgb = ColorMath.HsvToRgb(720, 2, -1);
        Assert.Equal(ThemeColor.Black, rgb);

        var white = ColorMath.HsvToRgb(-360, -1, 2);
        Assert.Equal(ThemeColor.White, white);
    }

    [Fact]
    public void HsvToRgb_WrapsHue()
    {
        Assert.Equal(ColorMath.HsvToRgb(10, 1, 1), ColorMath.HsvToRgb(370, 1, 1));
    }
}
