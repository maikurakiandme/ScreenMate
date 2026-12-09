using ScreenMate.Core.Themes;

namespace ScreenMate.Tests;

/// <summary>
/// 窗口材质计划（纯逻辑）：版本门槛与降级路径。
/// </summary>
public sealed class ThemeBackdropTests
{
    [Fact]
    public void Win11GetsMica()
    {
        var plan = ThemeBackdrop.Plan(22621, dark: true);

        Assert.Equal(WindowBackdropKind.Mica, plan.Kind);
        Assert.Equal(ThemeBackdrop.BackdropMica, plan.DwmBackdropValue);
        Assert.True(plan.TranslucentSurface);
        Assert.True(plan.UseImmersiveDarkMode);
        Assert.Equal(ThemeBackdrop.CornerPreferRounded, plan.CornerPreference);
    }

    [Fact]
    public void Win10GetsNoMaterialAndStaysOpaque()
    {
        var plan = ThemeBackdrop.Plan(19045, dark: true);

        Assert.Equal(WindowBackdropKind.None, plan.Kind);

        // 关键：没有材质时**表面必须保持不透明** ——
        // 半透明而无 backdrop，窗口会露出一片灰底（比实心难看得多）。
        Assert.False(plan.TranslucentSurface);
        Assert.Equal(ThemeBackdrop.CornerDefault, plan.CornerPreference);
    }

    [Fact]
    public void LightThemeKeepsLightTitleBar()
    {
        var plan = ThemeBackdrop.Plan(22621, dark: false);

        Assert.False(plan.UseImmersiveDarkMode);
    }

    [Fact]
    public void AcrylicCanBeRequested()
    {
        var plan = ThemeBackdrop.Plan(22621, dark: false, WindowBackdropKind.Acrylic);

        Assert.Equal(WindowBackdropKind.Acrylic, plan.Kind);
        Assert.Equal(ThemeBackdrop.BackdropAcrylic, plan.DwmBackdropValue);
    }

    [Fact]
    public void SupportBoundaryIsWin11_22H2()
    {
        Assert.False(ThemeBackdrop.IsSupported(22000));
        Assert.True(ThemeBackdrop.IsSupported(22621));
    }
}
