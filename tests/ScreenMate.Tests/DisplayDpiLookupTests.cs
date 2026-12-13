using System.Collections.Generic;
using ScreenMate.Core.Display;
using Xunit;

namespace ScreenMate.Tests;

/// <summary>按坐标查显示器 DPI 的纯逻辑（从组合根下沉时带的回归网）。</summary>
public class DisplayDpiLookupTests
{
    private static readonly IReadOnlyList<DisplayInfo> Screens = new[]
    {
        new DisplayInfo("a", "主屏", new ScreenRect(0, 0, 2880, 1800), IsPrimary: true, Dpi: 192),
        new DisplayInfo("b", "副屏", new ScreenRect(2880, 0, 1920, 1080), IsPrimary: false, Dpi: 96),
    };

    [Fact]
    public void ReturnsDpiOfScreenContainingPoint()
    {
        Assert.Equal(192, DisplayDpiLookup.DpiAt(Screens, 10, 10));
        Assert.Equal(96, DisplayDpiLookup.DpiAt(Screens, 3000, 500));
    }

    [Fact]
    public void BoundaryIsHalfOpen()
    {
        // 点在右/下边缘上属于下一块屏（或屏外），与原实现一致。
        Assert.Equal(192, DisplayDpiLookup.DpiAt(Screens, 2879, 1799));
        Assert.Equal(96, DisplayDpiLookup.DpiAt(Screens, 2880, 1799));
    }

    [Fact]
    public void FallsBackTo96OutsideAnyScreenOrMissingScreens()
    {
        Assert.Equal(96, DisplayDpiLookup.DpiAt(Screens, -5, -5));
        Assert.Equal(96, DisplayDpiLookup.DpiAt(null, 0, 0));
    }

    [Fact]
    public void ZeroDpiFallsBackTo96()
    {
        var zeroDpi = new[] { new DisplayInfo("c", "屏", new ScreenRect(0, 0, 100, 100), IsPrimary: true, Dpi: 0) };
        Assert.Equal(96, DisplayDpiLookup.DpiAt(zeroDpi, 5, 5));
    }
}
