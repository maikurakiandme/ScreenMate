using ScreenMate.Core.Themes;

namespace ScreenMate.Tests;

/// <summary>
/// 强调色模式解析（<see cref="AccentModes" />）与预设色板（<see cref="ThemeAccentPresets" />）。
/// 2026-12-12：设置里的强调色从「只显示」升级成「跟随系统 / 色块 / 自定义」。
/// </summary>
public sealed class AccentModesTests
{
    [Fact]
    public void ParseFallsBackToSystemForUnknownValues()
    {
        Assert.Equal(AccentMode.System, AccentModes.Parse(null));
        Assert.Equal(AccentMode.System, AccentModes.Parse(string.Empty));
        Assert.Equal(AccentMode.System, AccentModes.Parse("bogus"));
        Assert.Equal(AccentMode.System, AccentModes.Parse("SYSTEM"));
        Assert.Equal(AccentMode.Custom, AccentModes.Parse("custom"));
        Assert.Equal(AccentMode.Custom, AccentModes.Parse(" Custom "));
    }

    [Fact]
    public void ToValueRoundTrips()
    {
        Assert.Equal("system", AccentModes.ToValue(AccentMode.System));
        Assert.Equal("custom", AccentModes.ToValue(AccentMode.Custom));
        Assert.Equal(AccentMode.Custom, AccentModes.Parse(AccentModes.ToValue(AccentMode.Custom)));
        Assert.Equal(AccentMode.System, AccentModes.Parse(AccentModes.ToValue(AccentMode.System)));
    }

    [Theory]
    [InlineData("#0078D4", 0x00, 0x78, 0xD4)]
    [InlineData("0078D4", 0x00, 0x78, 0xD4)]
    [InlineData("#abc", 0xAA, 0xBB, 0xCC)]
    [InlineData("  #107C10 ", 0x10, 0x7C, 0x10)]
    public void ResolveCustomAcceptsHexWithOrWithoutHash(string input, byte r, byte g, byte b)
    {
        var color = AccentModes.ResolveCustom(input);

        Assert.NotNull(color);
        Assert.Equal(r, color.Value.R);
        Assert.Equal(g, color.Value.G);
        Assert.Equal(b, color.Value.B);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("不是颜色")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    public void ResolveCustomRejectsGarbage(string? input)
    {
        Assert.Null(AccentModes.ResolveCustom(input));
    }

    [Fact]
    public void ResolveOnlyUsesCustomColorInCustomMode()
    {
        // 跟随系统：哪怕颜色值是合法的，也不能盖住系统强调色。
        Assert.Null(AccentModes.Resolve(AccentMode.System, "#0078D4"));
        Assert.NotNull(AccentModes.Resolve(AccentMode.Custom, "#0078D4"));

        // 自定义但颜色写坏 → 退回跟随系统，不能拿垃圾值当基色。
        Assert.Null(AccentModes.Resolve(AccentMode.Custom, "bogus"));
    }

    [Fact]
    public void PresetsAreDistinctAndParseable()
    {
        Assert.NotEmpty(ThemeAccentPresets.All);

        var hexes = ThemeAccentPresets.All.Select(p => p.Color.ToHexRgb()).ToList();
        Assert.Equal(hexes.Count, hexes.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        foreach (var preset in ThemeAccentPresets.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(preset.Name));
            Assert.Equal(preset.Color, ThemeColor.Parse(preset.Color.ToHexRgb()));
        }
    }
}
