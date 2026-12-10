using ScreenMate.Core.Themes;

namespace ScreenMate.Tests;

/// <summary>强调色派生与系统调色板解析（纯逻辑）。</summary>
public sealed class ThemeAccentTests
{
    /// <summary>深色表面（页面底）。</summary>
    private static readonly ThemeColor DarkSurface = ThemeTokens.ColorOf("SurfaceBase", ThemeVariant.Dark)!.Value;

    /// <summary>浅色表面（页面底）。</summary>
    private static readonly ThemeColor LightSurface = ThemeTokens.ColorOf("SurfaceBase", ThemeVariant.Light)!.Value;

    [Fact]
    public void HoverAndPressedMoveAwayFromTheSurface()
    {
        // 深色表面上变亮、浅色表面上变暗（官方方向），且按下比悬停走得更远。
        var accent = ThemeAccent.Derive(ThemeColor.Parse("#0F6CBD"), DarkSurface);
        Assert.True(accent.Hover.RelativeLuminance() > accent.Base.RelativeLuminance());
        Assert.True(accent.Pressed.RelativeLuminance() > accent.Hover.RelativeLuminance());

        var onLight = ThemeAccent.Derive(ThemeColor.Parse("#0F6CBD"), LightSurface);
        Assert.True(onLight.Hover.RelativeLuminance() < onLight.Base.RelativeLuminance());
        Assert.True(onLight.Pressed.RelativeLuminance() < onLight.Hover.RelativeLuminance());
    }

    [Fact]
    public void LightenStaysInGamut()
    {
        // 回归：以前用 HSL 提亮高饱和色会算出超出 0..255 的通道，强转 byte 回绕 → 颜色被改坏。
        foreach (var hex in new[] { "#0F6CBD", "#0078D4", "#FF6452", "#00CC6A", "#FDE300", "#000000", "#FFFFFF" })
        {
            var color = ThemeColor.Parse(hex);
            for (var delta = -0.5; delta <= 0.5; delta += 0.02)
            {
                var shifted = ThemeAccent.Lighten(color, delta);
                Assert.InRange(shifted.R, (byte)0, (byte)255);
                Assert.InRange(shifted.G, (byte)0, (byte)255);
                Assert.InRange(shifted.B, (byte)0, (byte)255);
                Assert.Equal(color.A, shifted.A);
            }
        }
    }

    [Theory]
    [InlineData("#0F6CBD")]
    [InlineData("#FFFFFF")]
    [InlineData("#000000")]
    [InlineData("#FFC857")]
    public void OnAccentIsReadableOnTheAccent(string accentHex)
    {
        var accent = ThemeAccent.Derive(ThemeColor.Parse(accentHex), LightSurface);

        var ratio = ThemeColor.ContrastRatio(accent.OnAccent, accent.Base);
        Assert.True(ratio >= 4.5, $"{accentHex} 上的文字对比度只有 {ratio:F2}");
    }

    [Theory]
    [InlineData("#0F6CBD")]
    [InlineData("#0078D4")]
    [InlineData("#2899F5")]
    [InlineData("#C50F1F")]
    [InlineData("#107C10")]
    [InlineData("#F7630C")]
    [InlineData("#1A1A1A")]
    [InlineData("#F5F5F5")]
    public void AccentForegroundIsReadableOnEverySurface(string accentHex)
    {
        var color = ThemeColor.Parse(accentHex);

        foreach (var surface in new[] { LightSurface, DarkSurface })
        {
            var accent = ThemeAccent.Derive(color, surface);
            var ratio = ThemeColor.ContrastRatio(accent.Foreground, surface);
            Assert.True(ratio >= ThemeAccent.TextContrastFloor, $"{accentHex} 在表面上文字对比度只有 {ratio:F2}");
        }
    }

    [Theory]
    [InlineData("#0F6CBD")]
    [InlineData("#0078D4")]
    [InlineData("#106EBE")]
    [InlineData("#C50F1F")]
    [InlineData("#107C10")]
    [InlineData("#F7630C")]
    [InlineData("#1A1A1A")]
    public void AccentForegroundIsReadableOnTheGlassOverAWhiteWallpaper(string accentHex)
    {
        // 副屏玻璃层压在**纯白**壁纸上是最坏情况；强调色文字（参考线、「今天」高亮）必须仍然可读。
        var accent = ThemeAccent.Derive(ThemeColor.Parse(accentHex), DarkSurface);
        var ratio = ThemeColor.ContrastRatio(accent.ForegroundOnGlass, ThemeTokens.GlassOverWhite);
        Assert.True(ratio >= ThemeAccent.TextContrastFloor, $"{accentHex} 在玻璃层上文字对比度只有 {ratio:F2}");
    }

    [Fact]
    public void BestForegroundPicksTheHigherContrast()
    {
        Assert.Equal(ThemeColor.White, ThemeAccent.BestForeground(ThemeColor.Parse("#101010")));
        Assert.Equal(ThemeColor.Black, ThemeAccent.BestForeground(ThemeColor.Parse("#F0F0F0")));
    }

    [Fact]
    public void SubtleSitsBetweenSurfaceAndAccent()
    {
        var accent = ThemeAccent.Derive(ThemeColor.Parse("#0F6CBD"), LightSurface);

        // 弱背景是「强调色淡抹在表面上」→ 亮度介于表面色与强调色之间。
        Assert.True(accent.Subtle.RelativeLuminance() < LightSurface.RelativeLuminance());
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
