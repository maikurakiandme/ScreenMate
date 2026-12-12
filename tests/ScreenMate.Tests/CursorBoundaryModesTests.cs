using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// 光标边界模式（<see cref="CursorBoundaryModes" />）：自动解算与默认值。
/// 2026-12-12：默认从「保守」改成「自动（推荐）」，且自动**只解算不回写**设置。
/// </summary>
public sealed class CursorBoundaryModesTests
{
    [Fact]
    public void NewInstallDefaultIsAuto()
    {
        // 与界面上标的「自动（推荐）」一致（以前默认保守，界面却推荐自动，自相矛盾）。
        Assert.True(CursorBoundaryModes.IsAuto(new AppSettings().CursorBoundaryMode));
    }

    [Fact]
    public void AutoPicksExactWhenOverlayIsOffAndSmartWhenOn()
    {
        Assert.Equal(CursorBoundaryModes.Exact, CursorBoundaryModes.ResolveEffective(CursorBoundaryModes.Auto, multiPlaneOverlayDisabled: true));
        Assert.Equal(CursorBoundaryModes.Smart, CursorBoundaryModes.ResolveEffective(CursorBoundaryModes.Auto, multiPlaneOverlayDisabled: false));

        // 未设置也算自动。
        Assert.Equal(CursorBoundaryModes.Smart, CursorBoundaryModes.ResolveEffective(null, multiPlaneOverlayDisabled: false));
        Assert.Equal(CursorBoundaryModes.Exact, CursorBoundaryModes.ResolveEffective("  ", multiPlaneOverlayDisabled: true));
    }

    [Fact]
    public void ExplicitModesAreNeverRewritten()
    {
        foreach (var mpoDisabled in new[] { true, false })
        {
            Assert.Equal(CursorBoundaryModes.Smart, CursorBoundaryModes.ResolveEffective(CursorBoundaryModes.Smart, mpoDisabled));
            Assert.Equal(CursorBoundaryModes.Exact, CursorBoundaryModes.ResolveEffective(CursorBoundaryModes.Exact, mpoDisabled));
            Assert.Equal(CursorBoundaryModes.Conservative, CursorBoundaryModes.ResolveEffective(CursorBoundaryModes.Conservative, mpoDisabled));
        }
    }

    [Fact]
    public void UnknownValueFallsBackToExactSemantics()
    {
        // 未知值历史上就等价于精确（保守 / 智能两种限制都不开）。
        Assert.Equal(CursorBoundaryModes.Exact, CursorBoundaryModes.ResolveEffective("bogus", multiPlaneOverlayDisabled: false));
        Assert.Equal(CursorBoundaryModes.Exact, CursorBoundaryModes.ResolveEffective("bogus", multiPlaneOverlayDisabled: true));
    }
}
