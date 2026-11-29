using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Tests;

/// <summary>
/// 「外接屏拼在主屏任意方向 / 任意拼接位置」的几何矩阵（目标 1 的补强，docs/design/22）：
/// 上/下/左/右/四角斜接/部分相邻/超宽副屏，保守内缩与接缝带都必须给出正确答案。
/// 右侧与斜角的更多组合见 <see cref="CursorBoundaryTests" /> 与 <see cref="SeamCursorZoneTests" />。
/// </summary>
public class CursorPositionMatrixTests
{
    private static ScreenRect Primary => new(0, 0, 2880, 1800);

    /// <summary>四边都有墨迹的 I 型光标（96 DPI 度量，主屏按 200% 换算）。</summary>
    private static CursorMetrics IBeam200 => new(32, 32, 16, 16, 96, InkLeft: 11, InkRight: 10, InkUp: 11, InkDown: 10);

    private static MonitorBounds At(int x, int y, int w = 2560, int h = 1080, int dpi = 96)
        => new(new ScreenRect(x, y, w, h), dpi);

    [Fact]
    public void 副屏在上方_产生上边接管带()
    {
        var zones = SeamCursorZones.Compute(Primary, new[] { At(1000, -1080, 1280, 1080) }, IBeam200, 192, preRoll: 0);

        var zone = Assert.Single(zones);
        Assert.Equal(SeamEdge.Top, zone.Edge);
    }

    [Fact]
    public void 副屏在下方_产生下边接管带()
    {
        var zones = SeamCursorZones.Compute(Primary, new[] { At(1000, 1800, 1280, 720) }, IBeam200, 192, preRoll: 0);

        var zone = Assert.Single(zones);
        Assert.Equal(SeamEdge.Bottom, zone.Edge);
    }

    [Fact]
    public void 副屏在左侧_产生左边接管带()
    {
        var zones = SeamCursorZones.Compute(Primary, new[] { At(-1280, 300, 1280, 1200) }, IBeam200, 192, preRoll: 0);

        var zone = Assert.Single(zones);
        Assert.Equal(SeamEdge.Left, zone.Edge);
    }

    [Fact]
    public void 斜角相接_右上角_右边与上边都算接缝()
    {
        // 副屏只跟主屏右上角一个点相接：光标墨迹从右边和上边都能伸过去 → 两条边都要接管。
        var corner = new[] { At(2880, -1080, 1280, 1080) };

        var edges = CursorBoundary.FindAdjacentEdges(Primary, corner, IBeam200, 192);

        Assert.Equal(new[] { SeamEdge.Right, SeamEdge.Top }, edges.OrderBy(e => e).ToArray());
    }

    [Fact]
    public void 斜角相接_保守模式双边同时内缩()
    {
        var inset = CursorBoundary.ComputeInsetRect(Primary, new[] { At(2880, -1080, 1280, 1080) }, IBeam200, 192);

        // 右边内缩 InkRight、上边内缩 InkUp（含端点换算 + 1px 余量）；左/下没有相邻屏不缩。
        Assert.Equal(Primary.Right - 22, inset.Right);
        Assert.Equal(Primary.Y + 24, inset.Y);
        Assert.Equal(Primary.X, inset.X);
        Assert.Equal(Primary.Bottom, inset.Bottom);
    }

    [Fact]
    public void 下方副屏比主屏宽_接缝带钳在主屏横向范围内()
    {
        // 副屏横向从 -1000 到 3880（比主屏宽）→ 接缝带只覆盖主屏的 [0, 2880)。
        // （超宽副屏在右下角外侧也会命中右接缝的「探头带」，几何上正确，这里只断言下边带的钳制。）
        var zones = SeamCursorZones.Compute(Primary, new[] { At(-1000, 1800, 4880, 720) }, IBeam200, 192, preRoll: 0);

        var zone = zones.Single(z => z.Edge == SeamEdge.Bottom);
        Assert.Equal(SeamEdge.Bottom, zone.Edge);
        Assert.Equal(0, zone.Range.X);
        Assert.Equal(2880, zone.Range.Right);
    }

    [Fact]
    public void 上边接缝带按墨迹横向外扩()
    {
        // 副屏只占主屏顶部 x∈[1000,2280]，但墨迹横向有延伸 →
        // 热点在接缝段外侧一点时墨迹仍能碰到副屏下边缘 → 覆盖段按墨迹外扩。
        var zones = SeamCursorZones.Compute(Primary, new[] { At(1000, -1080, 1280, 1080) }, IBeam200, 192, preRoll: 0);

        var zone = Assert.Single(zones);
        Assert.Equal(SeamEdge.Top, zone.Edge);
        Assert.Equal(1000 - 22, zone.Range.X);   // 左外扩 = InkRight（热点在左，墨迹向右伸）
        Assert.Equal(2280 + 24, zone.Range.Right); // 右外扩 = InkLeft
    }
}
