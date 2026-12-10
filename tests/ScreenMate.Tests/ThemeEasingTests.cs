using ScreenMate.Core.Themes;

namespace ScreenMate.Tests;

/// <summary>
/// 缓动曲线解析（规范：docs/design/40 §八 —— 曲线只用官方档位）。
/// </summary>
public sealed class ThemeEasingTests
{
    [Theory]
    [InlineData("EasingStandard")]
    [InlineData("EasingEasyEaseMax")]
    [InlineData("EasingDecelerate")]
    [InlineData("EasingAccelerate")]
    public void EveryEasingTokenParsesIntoAValidKeySpline(string tokenName)
    {
        var token = ThemeTokens.Texts.First(t => string.Equals(t.Name, tokenName, StringComparison.Ordinal));

        Assert.True(ThemeEasing.TryParseKeySpline(token.Value, out var curve), $"解析失败：{token.Value}");
        Assert.True(curve.IsValidForKeySpline);
    }

    [Fact]
    public void ParsesTheOfficialStandardCurve()
    {
        Assert.True(ThemeEasing.TryParseCubicBezier("cubic-bezier(0.33, 0, 0.67, 1)", out var curve));

        Assert.Equal(0.33, curve.X1, 3);
        Assert.Equal(0, curve.Y1, 3);
        Assert.Equal(0.67, curve.X2, 3);
        Assert.Equal(1, curve.Y2, 3);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("linear")]
    [InlineData("cubic-bezier(0.33, 0, 0.67)")]
    [InlineData("cubic-bezier(a, b, c, d)")]
    [InlineData("cubic-bezier(0.33, 0, 0.67, 1")]
    public void RejectsAnythingThatIsNotACubicBezier(string? value)
        => Assert.False(ThemeEasing.TryParseCubicBezier(value, out _));

    [Fact]
    public void RejectsControlPointsOutsideTheUnitRangeForKeySpline()
    {
        // x 越界时 WPF 的 KeySpline 会抛异常 → 必须在解析层就拦下，别等到 XAML 加载时炸。
        Assert.True(ThemeEasing.TryParseCubicBezier("cubic-bezier(1.5, 0, 0.67, 1)", out var curve));
        Assert.False(curve.IsValidForKeySpline);
        Assert.False(ThemeEasing.TryParseKeySpline("cubic-bezier(1.5, 0, 0.67, 1)", out _));
    }
}
