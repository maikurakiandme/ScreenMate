using ScreenMate.Core.Themes;

namespace ScreenMate.Tests;

/// <summary>
/// 设计 token 表的完备性与可读性约束（规范：docs/design/40-fluent-design-standard.md）。
///
/// <para>这些断言的价值：**肉眼查不出来的错**在这里会红 ——
/// 取值跑到官方 ramp 之外、深浅两套配错、玻璃层太透导致壁纸上的字看不清、
/// 圆角 / 间距 / 时长跑到体系外。</para>
/// </summary>
public sealed class ThemeTokensTests
{
    /// <summary>正文对比度下限（WCAG AA）。</summary>
    private const double TextContrastFloor = 4.5;

    /// <summary>图形 / 非文本对比度下限（WCAG 1.4.11）。</summary>
    private const double GraphicContrastFloor = 3.0;

    /// <summary>官方圆角档位（borderRadius*）。</summary>
    private static readonly double[] AllowedRadii = [0, 2, 4, 6, 8, 12, 16, 24, 32, 40, 10000];

    /// <summary>官方间距档位（size20…size560）。</summary>
    private static readonly double[] AllowedSpaces = [2, 4, 6, 8, 10, 12, 16, 20, 24, 28, 32, 36, 40, 48, 52, 56];

    /// <summary>官方 Windows 字阶字号。</summary>
    private static readonly double[] AllowedFontSizes = [12, 14, 18, 20, 28, 40, 68];

    /// <summary>官方 Windows 字阶行高。</summary>
    private static readonly double[] AllowedLineHeights = [16, 20, 24, 28, 36, 52, 92];

    /// <summary>官方动效时长档位。</summary>
    private static readonly double[] AllowedDurations = [50, 100, 150, 200, 250, 300, 400, 500];

    /// <summary>可用字重。</summary>
    private static readonly double[] AllowedWeights = [400, 600, 700];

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
        Assert.Equal("--radius-medium", ThemeNaming.ToCssVariable("RadiusMedium"));
        Assert.Equal("--font-size-body", ThemeNaming.ToCssVariable("FontSizeBody"));
        Assert.Equal("--space-16", ThemeNaming.ToCssVariable("Space16"));
        Assert.Equal("--font-weight-semi-bold", ThemeNaming.ToCssVariable("FontWeightSemiBold"));
        Assert.Equal("SurfaceBaseBrush", ThemeNaming.ToBrushKey("SurfaceBase"));
        Assert.Equal("RadiusMediumValue", ThemeNaming.ToNumberKey("RadiusMedium"));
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
                         "SurfaceBase", "SurfaceWindow", "SurfaceSecondary", "SurfaceTertiary", "SurfaceCard",
                         "SurfaceRaised", "SubtleHover", "SubtlePressed", "SubtleSelected",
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
    public void DashboardGlassKeepsEveryTextTokenReadableOnAnyWallpaper()
    {
        // 副屏卡片是半透明玻璃层压在**任意壁纸**上 → 必须对最亮（纯白）和最暗（纯黑）壁纸都保持正文可读。
        // 回归：以前只断言主文本，**次要 / 弱提示文字在纯白壁纸上只有 3.07:1** 就是这么漏出去的。
        foreach (var wallpaper in new[] { ThemeTokens.GlassOverWhite, ThemeTokens.GlassOverBlack })
        {
            foreach (var textToken in new[] { "TextPrimary", "TextSecondary", "TextTertiary" })
            {
                var text = ThemeTokens.ColorOf(textToken, ThemeVariant.Dark)!.Value;
                var ratio = ThemeColor.ContrastRatio(text, wallpaper);
                Assert.True(ratio >= TextContrastFloor, $"{textToken} 在玻璃层上对比度只有 {ratio:F2}");
            }
        }
    }

    [Fact]
    public void DashboardGlassKeepsDataAndStatusColorsDistinguishable()
    {
        // 数据色是「图形」（进度条 / 圆点）→ 3:1；过热红与警告橙还被当**文字**用 → 4.5:1。
        var cases = new (string Token, double Floor)[]
        {
            ("DataCpu", GraphicContrastFloor),
            ("DataMem", GraphicContrastFloor),
            ("DataGpu", GraphicContrastFloor),
            ("DataHot", TextContrastFloor),
            ("Warning", TextContrastFloor),
        };

        foreach (var wallpaper in new[] { ThemeTokens.GlassOverWhite, ThemeTokens.GlassOverBlack })
        {
            foreach (var (token, floor) in cases)
            {
                var color = ThemeTokens.ColorOf(token, ThemeVariant.Dark)!.Value;
                var ratio = ThemeColor.ContrastRatio(color, wallpaper);
                Assert.True(ratio >= floor, $"{token} 在玻璃层上对比度只有 {ratio:F2}（需要 {floor}）");
            }
        }
    }

    [Fact]
    public void RadiiAndSpacingComeFromTheOfficialRamp()
    {
        foreach (var token in ThemeTokens.Numbers.Where(n => n.Name.StartsWith("Radius", StringComparison.Ordinal)))
        {
            Assert.Contains(token.Value, AllowedRadii);
        }

        var spaces = ThemeTokens.Numbers.Where(n => n.Name.StartsWith("Space", StringComparison.Ordinal)).ToList();
        foreach (var token in spaces)
        {
            Assert.Contains(token.Value, AllowedSpaces);
        }

        // 间距必须严格递增（档位乱了说明有人插过值）。
        var values = spaces.Select(s => s.Value).ToList();
        Assert.Equal(values.OrderBy(v => v).ToList(), values);
    }

    [Fact]
    public void TypeAndMotionComeFromTheOfficialRamp()
    {
        foreach (var token in ThemeTokens.Numbers.Where(n => n.Name.StartsWith("FontSize", StringComparison.Ordinal)))
        {
            Assert.Contains(token.Value, AllowedFontSizes);
        }

        foreach (var token in ThemeTokens.Numbers.Where(n => n.Name.StartsWith("LineHeight", StringComparison.Ordinal)))
        {
            Assert.Contains(token.Value, AllowedLineHeights);
        }

        foreach (var token in ThemeTokens.Numbers.Where(n => n.Name.StartsWith("FontWeight", StringComparison.Ordinal)))
        {
            Assert.Contains(token.Value, AllowedWeights);
        }

        foreach (var token in ThemeTokens.Numbers.Where(n => n.Name.StartsWith("Duration", StringComparison.Ordinal)))
        {
            Assert.Contains(token.Value, AllowedDurations);
        }
    }

    [Fact]
    public void EveryColorValueComesFromOfficialRampsOrRegisteredExtensions()
    {
        // 这是「取值不再拍脑袋」的硬门禁：十六进制只允许出现在 ThemeRamps（官方 global token）里，
        // 唯一的例外是登记在 ThemeTokens.Extensions 的扩展 token。
        var registered = ThemeTokens.Extensions.Select(e => e.Token).ToHashSet(StringComparer.Ordinal);

        foreach (var token in ThemeTokens.Colors)
        {
            if (registered.Contains(token.Name))
            {
                continue;
            }

            Assert.True(
                ThemeRamps.All.Contains(token.Light),
                $"{token.Name} 的浅色取值 {token.Light.ToHexArgb()} 不在官方 ramp 上（要么改用 ThemeRamps，要么登记为扩展）");
            Assert.True(
                ThemeRamps.All.Contains(token.Dark),
                $"{token.Name} 的深色取值 {token.Dark.ToHexArgb()} 不在官方 ramp 上（要么改用 ThemeRamps，要么登记为扩展）");
        }
    }

    [Fact]
    public void ExtensionsAreRegisteredAndUsed()
    {
        var names = ThemeTokens.Colors.Select(c => c.Name)
            .Concat(ThemeTokens.Numbers.Select(n => n.Name))
            .ToHashSet(StringComparer.Ordinal);

        // 登记过的扩展必须真的存在（登记簿不许有僵尸条目）。
        foreach (var (token, reason) in ThemeTokens.Extensions)
        {
            Assert.True(names.Contains(token), $"扩展登记簿里的 {token} 在 token 表里不存在");
            Assert.False(string.IsNullOrWhiteSpace(reason), $"扩展 {token} 没写理由");
        }

        // 标了「扩展」的 token 必须登记（否则就是偷偷绕过门禁）。
        foreach (var token in ThemeTokens.Colors.Where(c => c.Alias.StartsWith("扩展", StringComparison.Ordinal)))
        {
            Assert.Contains(token.Name, ThemeTokens.Extensions.Select(e => e.Token));
        }

        foreach (var token in ThemeTokens.Numbers.Where(n => n.Alias.StartsWith("扩展", StringComparison.Ordinal)))
        {
            Assert.Contains(token.Name, ThemeTokens.Extensions.Select(e => e.Token));
        }
    }

    [Fact]
    public void EveryTokenHasUsageAndAlias()
    {
        foreach (var token in ThemeTokens.Colors)
        {
            Assert.False(string.IsNullOrWhiteSpace(token.Usage), $"{token.Name} 没有用途说明");
            Assert.False(string.IsNullOrWhiteSpace(token.Alias), $"{token.Name} 没有标注官方 alias");
        }

        foreach (var token in ThemeTokens.Numbers)
        {
            Assert.False(string.IsNullOrWhiteSpace(token.Usage), $"{token.Name} 没有用途说明");
            Assert.False(string.IsNullOrWhiteSpace(token.Alias), $"{token.Name} 没有标注官方 alias");
        }

        foreach (var token in ThemeTokens.Texts)
        {
            Assert.False(string.IsNullOrWhiteSpace(token.Usage), $"{token.Name} 没有用途说明");
            Assert.False(string.IsNullOrWhiteSpace(token.Alias), $"{token.Name} 没有标注官方 alias");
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
