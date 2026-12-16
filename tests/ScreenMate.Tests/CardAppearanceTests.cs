using ScreenMate.Core.Settings;
using ScreenMate.Core.Themes;

namespace ScreenMate.Tests;

/// <summary>副屏卡片全局外观的钳制、旧设置兼容与填充色拼接（docs/design/40 §2.5）。</summary>
public sealed class CardAppearanceTests
{
    [Theory]
    [InlineData(null, 90)]
    [InlineData(0, 40)]
    [InlineData(39, 40)]
    [InlineData(40, 40)]
    [InlineData(75, 75)]
    [InlineData(100, 100)]
    [InlineData(250, 100)]
    public void 不透明度钳到合法范围(int? input, int expected)
        => Assert.Equal(expected, CardAppearance.NormalizeOpacity(input));

    [Theory]
    [InlineData(null, 30)]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(30, 30)]
    [InlineData(60, 60)]
    [InlineData(999, 60)]
    public void 模糊半径钳到合法范围(int? input, int expected)
        => Assert.Equal(expected, CardAppearance.NormalizeBlur(input));

    [Fact]
    public void 默认设置对应玻璃层默认观感()
    {
        var values = CardAppearance.Resolve(new AppSettings());

        Assert.Equal(90, values.OpacityPercent);
        Assert.Equal(30, values.BlurPx);
        Assert.True(values.Border);
    }

    [Fact]
    public void 旧设置没有模糊字段时按旧开关映射()
    {
        var enabled = CardAppearance.Resolve(new AppSettings { DashboardBlur = true, DashboardCardBlur = null });
        var disabled = CardAppearance.Resolve(new AppSettings { DashboardBlur = false, DashboardCardBlur = null });

        Assert.Equal(30, enabled.BlurPx);
        Assert.Equal(0, disabled.BlurPx);
    }

    [Fact]
    public void 新模糊字段存在时优先于旧开关()
    {
        var values = CardAppearance.Resolve(new AppSettings
        {
            DashboardBlur = true,
            DashboardCardBlur = 0,
        });

        Assert.Equal(0, values.BlurPx);
    }

    [Fact]
    public void 填充色取官方玻璃层颜色的RGB只换alpha()
    {
        var fill = ThemeTokens.GlassFillValue;

        Assert.Equal($"rgba({fill.R}, {fill.G}, {fill.B}, 0.9)", CardAppearance.FillCss(90));
        Assert.Equal($"rgba({fill.R}, {fill.G}, {fill.B}, 0.4)", CardAppearance.FillCss(40));
        Assert.Equal($"rgba({fill.R}, {fill.G}, {fill.B}, 1)", CardAppearance.FillCss(100));
    }

    [Fact]
    public void 填充色越界值先钳制再拼接()
    {
        var fill = ThemeTokens.GlassFillValue;

        Assert.Equal($"rgba({fill.R}, {fill.G}, {fill.B}, 0.4)", CardAppearance.FillCss(1));
        Assert.Equal($"rgba({fill.R}, {fill.G}, {fill.B}, 1)", CardAppearance.FillCss(999));
    }
}
