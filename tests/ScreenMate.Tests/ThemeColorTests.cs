using ScreenMate.Core.Themes;

namespace ScreenMate.Tests;

/// <summary>
/// 主题颜色的解析 / 格式转换 / 对比度（纯逻辑）。
/// </summary>
public sealed class ThemeColorTests
{
    [Theory]
    [InlineData("#FFFFFF", 255, 255, 255, 255)]
    [InlineData("#000000", 0, 0, 0, 255)]
    [InlineData("#0F6CBD", 15, 108, 189, 255)]
    [InlineData("#B81A1A1A", 26, 26, 26, 184)] // WPF 字节序：AARRGGBB
    [InlineData("#FFF", 255, 255, 255, 255)]
    public void ParsesHexFormats(string text, int r, int g, int b, int a)
    {
        Assert.True(ThemeColor.TryParse(text, out var color));
        Assert.Equal(r, color.R);
        Assert.Equal(g, color.G);
        Assert.Equal(b, color.B);
        Assert.Equal(a, color.A);
    }

    [Theory]
    [InlineData("rgba(26, 26, 26, 0.72)", 26, 26, 26, 184)]
    [InlineData("rgb(15, 108, 189)", 15, 108, 189, 255)]
    public void ParsesRgbFunctions(string text, int r, int g, int b, int a)
    {
        Assert.True(ThemeColor.TryParse(text, out var color));
        Assert.Equal(r, color.R);
        Assert.Equal(g, color.G);
        Assert.Equal(b, color.B);
        Assert.Equal(a, color.A);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-color")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData("rgba(1, 2)")]
    public void RejectsInvalidText(string? text)
    {
        Assert.False(ThemeColor.TryParse(text, out _));
    }

    [Fact]
    public void ParseThrowsOnInvalidText()
        => Assert.Throws<FormatException>(() => ThemeColor.Parse("nope"));

    [Fact]
    public void ConvertsToEachOutputFormat()
    {
        var color = ThemeColor.Parse("#1A1A1A1A");

        Assert.Equal("#1A1A1A", color.ToHexRgb());
        Assert.Equal("#1A1A1A1A", color.ToHexArgb());
        Assert.Equal("rgba(26, 26, 26, 0.102)", color.ToCssRgba());
    }

    [Fact]
    public void ArgbAndCssUseDifferentByteOrders()
    {
        // 半透明色的经典坑：CSS 是 #RRGGBBAA，WPF 是 #AARRGGBB。
        // 两个方向的往返都必须还原出同一个颜色，否则半透明层会变成另一种颜色。
        var source = ThemeColor.Parse("#B81A1A1A");

        Assert.True(ThemeColor.TryParse(source.ToHexArgb(), out var fromArgb));
        Assert.True(ThemeColor.TryParse(source.ToHexRgb(), out var fromRgb));
        Assert.True(ThemeColor.TryParse(source.ToCssRgba(), out var fromRgba));

        Assert.Equal(source, fromArgb);
        Assert.Equal(source, fromRgba);

        // #RRGGBB **不带 alpha** → 解析回来是不透明色（这正是两种格式不能混用的原因）。
        Assert.Equal(source.R, fromRgb.R);
        Assert.Equal(255, fromRgb.A);
    }

    [Fact]
    public void ContrastRatioHasKnownAnchors()
    {
        Assert.Equal(21d, ThemeColor.ContrastRatio(ThemeColor.White, ThemeColor.Black), 2);
        Assert.Equal(1d, ThemeColor.ContrastRatio(ThemeColor.White, ThemeColor.White), 5);
    }

    [Fact]
    public void CompositeOverBlendsAlpha()
    {
        var half = ThemeColor.Parse("#80FFFFFF");
        var overBlack = ThemeColor.CompositeOver(half, ThemeColor.Black);

        // 半透明白压黑底 → 中灰
        Assert.InRange(overBlack.R, 126, 130);
        Assert.Equal(255, overBlack.A);
    }
}
