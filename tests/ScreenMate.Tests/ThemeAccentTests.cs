using ScreenMate.Core.Themes;

namespace ScreenMate.Tests;

/// <summary>强调色派生与系统调色板解析（纯逻辑）。</summary>
public sealed class ThemeAccentTests
{
    [Fact]
    public void HoverAndPressedGetLighter()
    {
        var baseColor = ThemeColor.Parse("#0F6CBD");
        var accent = ThemeAccent.Derive(baseColor, ThemeColor.Parse("#FFFFFF"));

        Assert.True(accent.Hover.RelativeLuminance() > baseColor.RelativeLuminance());
        Assert.True(accent.Pressed.RelativeLuminance() > accent.Hover.RelativeLuminance());
    }

    [Fact]
    public void DarkAccentGetsLighterToo()
    {
        // 深色强调色往上加亮度不能溢出（HSL 的 L 会被钳到 1）。
        var baseColor = ThemeColor.Parse("#0A0A0A");
        var accent = ThemeAccent.Derive(baseColor, ThemeColor.Parse("#FFFFFF"));

        Assert.True(accent.Pressed.R <= 255);
        Assert.True(accent.Pressed.RelativeLuminance() >= accent.Hover.RelativeLuminance());
    }

    [Theory]
    [InlineData("#0F6CBD")]
    [InlineData("#FFFFFF")]
    [InlineData("#000000")]
    [InlineData("#FFC857")]
    public void OnAccentIsReadableOnTheAccent(string accentHex)
    {
        var baseColor = ThemeColor.Parse(accentHex);
        var accent = ThemeAccent.Derive(baseColor, ThemeColor.Parse("#FFFFFF"));

        var ratio = ThemeColor.ContrastRatio(accent.OnAccent, accent.Base);
        Assert.True(ratio >= 4.5, $"{accentHex} 上的文字对比度只有 {ratio:F2}");
    }

    [Fact]
    public void BestForegroundPicksTheHigherContrast()
    {
        Assert.Equal(ThemeColor.White, ThemeAccent.BestForeground(ThemeColor.Parse("#101010")));
        Assert.Equal(ThemeColor.Black, ThemeAccent.BestForeground(ThemeColor.Parse("#F0F0F0")));
    }

    [Fact]
    public void SubtleSitsCloseToTheSurface()
    {
        var surface = ThemeColor.Parse("#FFFFFF");
        var accent = ThemeAccent.Derive(ThemeColor.Parse("#0F6CBD"), surface);

        // 弱背景是「强调色淡抹在表面上」→ 亮度介于表面色与强调色之间（白色表面上是一层淡蓝）。
        Assert.True(accent.Subtle.RelativeLuminance() < surface.RelativeLuminance());
        Assert.True(accent.Subtle.RelativeLuminance() > ThemeColor.Parse("#0F6CBD").RelativeLuminance());
    }

    [Fact]
    public void PaletteReadsTheFourthEntryInBgrOrder()
    {
        var palette = new byte[ThemeAccentPalette.PaletteBytes];

        // 第 4 项（索引 3）= 0x00BBGGRR → 红 0x12、绿 0x34、蓝 0x56
        palette[12] = 0x12;
        palette[13] = 0x34;
        palette[14] = 0x56;
        palette[15] = 0x00;

        Assert.True(ThemeAccentPalette.TryReadAccent(palette, out var accent));
        Assert.Equal(0x12, accent.R);
        Assert.Equal(0x34, accent.G);
        Assert.Equal(0x56, accent.B);
    }

    [Fact]
    public void PaletteRejectsShortOrEmptyData()
    {
        Assert.False(ThemeAccentPalette.TryReadAccent(new byte[8], out _));
        Assert.False(ThemeAccentPalette.TryReadAccent(Array.Empty<byte>(), out _));
    }

    [Fact]
    public void PaletteRejectsAllZeroAccent()
    {
        // 没设置过强调色时那一项是全零 → 用默认色，不返回黑色。
        Assert.False(ThemeAccentPalette.TryReadAccent(new byte[ThemeAccentPalette.PaletteBytes], out _));
    }
}
