using ScreenMate.Core.Themes;

namespace ScreenMate.Tests;

/// <summary>
/// 设计 token 表的完备性与可读性约束（docs/design/38）。
///
/// <para>这些断言的价值：**肉眼查不出来的错**在这里会红 ——
/// 深浅两套配错、玻璃层太透导致壁纸上的字看不清、圆角/间距跑到体系外。</para>
/// </summary>
public sealed class ThemeTokensTests
{
    /// <summary>正文对比度下限（WCAG AA）。</summary>
    private const double TextContrastFloor = 4.5;

    [Fact]
    public void TokenNamesAreUnique()
    {
        Assert.Equal(ThemeTokens.Colors.Count, ThemeTokens.Colors.Select(c => c.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(ThemeTokens.Numbers.Count, ThemeTokens.Numbers.Select(n => n.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(ThemeTokens.Texts.Count, ThemeTokens.Texts.Select(t => t.Name).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void CssVariableNamesDoNotCollide()
    {
        var names = ThemeTokens.Colors.Select(c => ThemeNaming.ToCssVariable(c.Name))
            .Concat(ThemeTokens.Numbers.Select(n => ThemeNaming.ToCssVariable(n.Name)))
            .Concat(ThemeTokens.Texts.Select(t => ThemeNaming.ToCssVariable(t.Name)))
            .ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void NamingConventionsAreStable()
    {
        Assert.Equal("--surface-base", ThemeNaming.ToCssVariable("SurfaceBase"));
        Assert.Equal("--radius-md", ThemeNaming.ToCssVariable("RadiusMd"));
        Assert.Equal("--font-size-body-1", ThemeNaming.ToCssVariable("FontSizeBody1"));
        Assert.Equal("--space-4", ThemeNaming.ToCssVariable("Space4"));
        Assert.Equal("--font-weight-semi-bold", ThemeNaming.ToCssVariable("FontWeightSemiBold"));
        Assert.Equal("SurfaceBaseBrush", ThemeNaming.ToBrushKey("SurfaceBase"));
        Assert.Equal("RadiusMdValue", ThemeNaming.ToNumberKey("RadiusMd"));
    }

    [Theory]
    [InlineData("TextPrimary")]
    [InlineData("TextSecondary")]
    [InlineData("TextTertiary")]
    public void TextTokensAreReadableOnEverySurface(string textToken)
    {
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            var foreground = ThemeTokens.ColorOf(textToken, variant)!.Value;
            foreach (var surfaceToken in new[]
                     {
                         "SurfaceBase", "SurfaceWindow", "SurfaceSecondary", "SurfaceTertiary",
                         "SurfaceCard", "SubtleHover", "SubtleSelected",
                     })
            {
                var background = ThemeTokens.ColorOf(surfaceToken, variant)!.Value;
                var ratio = ThemeColor.ContrastRatio(foreground, background);
                Assert.True(
                    ratio >= TextContrastFloor,
                    $"{textToken} on {surfaceToken} ({variant}) 对比度只有 {ratio:F2}");
            }
        }
    }

    [Fact]
    public void TextOnAccentIsReadable()
    {
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            var foreground = ThemeTokens.ColorOf("OnAccent", variant)!.Value;
            var background = ThemeTokens.ColorOf("AccentBase", variant)!.Value;
            var ratio = ThemeColor.ContrastRatio(foreground, background);
            Assert.True(ratio >= TextContrastFloor, $"OnAccent on AccentBase ({variant}) 对比度只有 {ratio:F2}");
        }
    }

    [Fact]
    public void DisabledTextIsExemptButStillVisible()
    {
        // 禁用态在 WCAG 里豁免，但也不能完全看不见（用户要看清「这里有个控件，只是不能点」）。
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            var foreground = ThemeTokens.ColorOf("TextDisabled", variant)!.Value;
            var background = ThemeTokens.ColorOf("SurfaceBase", variant)!.Value;
            var ratio = ThemeColor.ContrastRatio(foreground, background);
            Assert.True(ratio >= 1.6, $"TextDisabled on SurfaceBase ({variant}) 对比度只有 {ratio:F2}");
        }
    }

    [Fact]
    public void DashboardGlassKeepsTextReadableOnAnyWallpaper()
    {
        // 副屏卡片是半透明玻璃层压在**任意壁纸**上 → 必须对最亮（纯白）和最暗（纯黑）
        // 壁纸都保持正文可读。这一条是「副屏可读性」的自动化闸门。
        var glass = ThemeTokens.ColorOf("GlassFill", ThemeVariant.Dark)!.Value;
        var text = ThemeTokens.ColorOf("TextPrimary", ThemeVariant.Dark)!.Value;

        foreach (var wallpaper in new[] { ThemeColor.White, ThemeColor.Black })
        {
            var effective = ThemeColor.CompositeOver(glass, wallpaper);
            var ratio = ThemeColor.ContrastRatio(text, effective);
            Assert.True(
                ratio >= TextContrastFloor,
                $"玻璃层压在 {(wallpaper == ThemeColor.White ? "纯白" : "纯黑")} 壁纸上对比度只有 {ratio:F2}");
        }
    }

    [Fact]
    public void RadiiAndSpacingStayInTheSystem()
    {
        var allowedRadii = new[] { 2d, 4d, 8d, 12d };
        foreach (var token in ThemeTokens.Numbers.Where(n => n.Name.StartsWith("Radius", StringComparison.Ordinal)))
        {
            Assert.Contains(token.Value, allowedRadii);
        }

        var spaces = ThemeTokens.Numbers.Where(n => n.Name.StartsWith("Space", StringComparison.Ordinal)).ToList();
        Assert.Equal(7, spaces.Count);
        foreach (var token in spaces)
        {
            Assert.Equal(0, token.Value % 4);
        }

        // 间距必须严格递增（档位乱了说明有人插过值）。
        var values = spaces.Select(s => s.Value).ToList();
        Assert.Equal(values.OrderBy(v => v).ToList(), values);
    }

    [Fact]
    public void FontSizesAndDurationsStayInTheSystem()
    {
        var allowedSizes = new[] { 10d, 12d, 14d, 16d, 20d, 24d };
        foreach (var token in ThemeTokens.Numbers.Where(n => n.Name.StartsWith("FontSize", StringComparison.Ordinal)))
        {
            Assert.Contains(token.Value, allowedSizes);
        }

        var allowedDurations = new[] { 100d, 200d, 300d };
        foreach (var token in ThemeTokens.Numbers.Where(n => n.Name.StartsWith("Duration", StringComparison.Ordinal)))
        {
            Assert.Contains(token.Value, allowedDurations);
        }
    }

    [Fact]
    public void EveryTokenHasUsageText()
    {
        foreach (var token in ThemeTokens.Colors)
        {
            Assert.False(string.IsNullOrWhiteSpace(token.Usage));
        }

        foreach (var token in ThemeTokens.Numbers)
        {
            Assert.False(string.IsNullOrWhiteSpace(token.Usage));
        }
    }

    [Theory]
    [InlineData(null, ThemeMode.Auto)]
    [InlineData("", ThemeMode.Auto)]
    [InlineData("auto", ThemeMode.Auto)]
    [InlineData("light", ThemeMode.Light)]
    [InlineData("DARK", ThemeMode.Dark)]
    [InlineData("  dark  ", ThemeMode.Dark)]
    [InlineData("乱写的", ThemeMode.Auto)]
    public void ModeParsingIsForgiving(string? value, ThemeMode expected)
        => Assert.Equal(expected, ThemeModes.Parse(value));

    [Theory]
    [InlineData(ThemeMode.Auto, true, ThemeVariant.Light)]
    [InlineData(ThemeMode.Auto, false, ThemeVariant.Dark)]
    [InlineData(ThemeMode.Light, false, ThemeVariant.Light)]
    [InlineData(ThemeMode.Dark, true, ThemeVariant.Dark)]
    public void ModeResolvesToVariant(ThemeMode mode, bool systemIsLight, ThemeVariant expected)
        => Assert.Equal(expected, ThemeModes.Resolve(mode, systemIsLight));

    [Fact]
    public void ModeRoundTripsThroughItsLiteral()
    {
        foreach (var mode in new[] { ThemeMode.Auto, ThemeMode.Light, ThemeMode.Dark })
        {
            Assert.Equal(mode, ThemeModes.Parse(ThemeModes.ToValue(mode)));
        }
    }
}
