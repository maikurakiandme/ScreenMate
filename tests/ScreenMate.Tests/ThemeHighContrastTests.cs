using ScreenMate.Core.Themes;

namespace ScreenMate.Tests;

/// <summary>
/// 高对比度映射表的约束（规范：docs/design/40 §九）。
///
/// <para>这些断言抓的是「加了新 token 但忘了给它高对比度角色」——
/// 那种错在正常主题下完全看不出来，只有用户开了高对比度才会发现某个控件还是我们自己的灰。</para>
/// </summary>
public sealed class ThemeHighContrastTests
{
    [Fact]
    public void EveryColorTokenHasAHighContrastRole()
    {
        var missing = ThemeTokens.Colors
            .Where(c => ThemeHighContrastMap.RoleOf(c.Name) is null)
            .Select(c => c.Name)
            .ToList();

        Assert.True(missing.Count == 0, "这些颜色 token 没有高对比度角色：\n" + string.Join("\n", missing));
    }

    [Fact]
    public void MapHasNoEntriesForUnknownTokens()
    {
        var known = ThemeTokens.Colors.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var unknown = ThemeHighContrastMap.Roles.Keys.Where(k => !known.Contains(k)).ToList();

        Assert.True(unknown.Count == 0, "映射表里有 token 表中不存在的条目：\n" + string.Join("\n", unknown));
    }

    [Fact]
    public void EveryRoleIsUsedAtLeastOnce()
    {
        // 防止出现「定义了却没人用」的角色（那种角色迟早和实际映射脱节）。
        var used = ThemeHighContrastMap.Roles.Values.ToHashSet();

        foreach (var role in Enum.GetValues<HighContrastRole>())
        {
            Assert.True(used.Contains(role), $"角色 {role} 在映射表里没被用到");
        }
    }

    [Theory]
    [InlineData("TextPrimary")]
    [InlineData("TextSecondary")]
    [InlineData("TextTertiary")]
    public void BodyTextStaysOnTheWindowTextColor(string token)
        => Assert.Equal(HighContrastRole.WindowText, ThemeHighContrastMap.RoleOf(token));

    [Fact]
    public void DisabledTextUsesGrayText()
        => Assert.Equal(HighContrastRole.GrayText, ThemeHighContrastMap.RoleOf("TextDisabled"));

    [Theory]
    [InlineData("AccentBase")]
    [InlineData("AccentHover")]
    [InlineData("AccentPressed")]
    [InlineData("AccentForeground")]
    public void AccentFollowsTheSystemHighlight(string token)
        => Assert.Equal(HighContrastRole.Highlight, ThemeHighContrastMap.RoleOf(token));

    [Fact]
    public void TextOnAccentUsesHighlightText()
    {
        Assert.Equal(HighContrastRole.HighlightText, ThemeHighContrastMap.RoleOf("OnAccent"));
        Assert.Equal(HighContrastRole.HighlightText, ThemeHighContrastMap.RoleOf("TextOnBrand"));
    }

    [Theory]
    [InlineData("SubtleHover")]
    [InlineData("SubtlePressed")]
    [InlineData("SubtleSelected")]
    public void NeutralInteractionStatesUseHighlight(string token)
        => Assert.Equal(HighContrastRole.Highlight, ThemeHighContrastMap.RoleOf(token));

    [Fact]
    public void TextOnInteractionStatesUsesHighlightText()
    {
        // 底色是 Highlight 时文字必须换成 HighlightText（模板的悬停 / 选中触发器会换前景色），
        // 否则白字压浅蓝底看不清。回归：2026-12-10 真机踩过（当时映射成 Control，悬停直接看不见）。
        Assert.Equal(HighContrastRole.HighlightText, ThemeHighContrastMap.RoleOf("SubtleHoverForeground"));
    }

    [Theory]
    [InlineData("SurfaceBase")]
    [InlineData("SurfaceWindow")]
    [InlineData("SurfaceCard")]
    [InlineData("SurfaceRaised")]
    public void SurfacesAllCollapseToTheWindowColor(string token)
        => Assert.Equal(HighContrastRole.Window, ThemeHighContrastMap.RoleOf(token));

    [Fact]
    public void StatusColorsFallBackToTextColors()
    {
        // 高对比度下颜色不承载语义（语义靠文字），状态色一律退成文字色 / 窗口底。
        foreach (var token in new[] { "Danger", "Success", "Warning", "Info" })
        {
            Assert.Equal(HighContrastRole.WindowText, ThemeHighContrastMap.RoleOf(token));
        }

        foreach (var token in new[] { "DangerBg", "SuccessBg", "WarningBg", "DangerBgStrong" })
        {
            Assert.Equal(HighContrastRole.Window, ThemeHighContrastMap.RoleOf(token));
        }
    }
}
