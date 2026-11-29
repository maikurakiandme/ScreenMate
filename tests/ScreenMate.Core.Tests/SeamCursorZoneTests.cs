using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Tests;

/// <summary>
/// 接缝区自绘光标的几何（docs/research/06-cursor-spill-across-monitors.md）。
///
/// 核心命题：
/// - 只有「主屏的某条边确实挨着别的显示器」才需要接管；
/// - 接管带宽度 = **该方向的墨迹延伸**（热点离接缝这么近，光标图像才会越过去）；
/// - 进出带要留**迟滞**，否则鼠标在带边缘抖动会反复接管/退出（会闪）。
/// </summary>
public class SeamCursorZoneTests
{
    private static ScreenRect Primary => new(0, 0, 2880, 1800);

    /// <summary>200% 缩放的箭头：墨迹在热点右侧 12px、下方 19px（归一化 96 DPI）。</summary>
    private static CursorMetrics Arrow200 => new(32, 32, 0, 0, 96, InkRight: 12, InkDown: 19);

    /// <summary>I 型光标：热点在中间，四边都有墨迹。</summary>
    private static CursorMetrics IBeam200 => new(32, 32, 16, 16, 96, InkLeft: 11, InkRight: 10, InkUp: 11, InkDown: 10);

    [Fact]
    public void 没有其它显示器时没有接缝()
    {
        var edges = CursorBoundary.FindAdjacentEdges(Primary, Array.Empty<MonitorBounds>(), Arrow200, 192);

        Assert.Empty(edges);
    }

    [Fact]
    public void 副屏在右边时只有右边缘是接缝()
    {
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 381, 2560, 1080), 96) };

        var edges = CursorBoundary.FindAdjacentEdges(Primary, others, Arrow200, 192);

        Assert.Equal(new[] { SeamEdge.Right }, edges);
    }

    [Fact]
    public void 箭头在左边不构成接缝()
    {
        // 箭头的热点在左上角，墨迹只往右/下 → 光标图像永远不会越过左接缝 → 不用接管。
        var others = new[] { new MonitorBounds(new ScreenRect(-2560, 0, 2560, 1080), 96) };

        var edges = CursorBoundary.FindAdjacentEdges(Primary, others, Arrow200, 192);

        Assert.Empty(edges);
    }

    [Fact]
    public void 热点居中的光标在左边也构成接缝()
    {
        // I 型光标热点在中间，四边都有墨迹 → 左接缝也会溢出。
        var others = new[] { new MonitorBounds(new ScreenRect(-2560, 0, 2560, 1080), 96) };

        var edges = CursorBoundary.FindAdjacentEdges(Primary, others, IBeam200, 192);

        Assert.Equal(new[] { SeamEdge.Left }, edges);
    }

    [Fact]
    public void 副屏离得很远时不构成接缝()
    {
        // 副屏在右边但中间有 200px 空白 → 光标越不过去（裁剪矩形本来就不允许越界）。
        var others = new[] { new MonitorBounds(new ScreenRect(3080, 0, 2560, 1080), 96) };

        var edges = CursorBoundary.FindAdjacentEdges(Primary, others, Arrow200, 192);

        Assert.Empty(edges);
    }

    [Fact]
    public void 接管带宽度等于该方向的墨迹延伸()
    {
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 381, 2560, 1080), 96) };

        var zones = SeamCursorZones.Compute(Primary, others, Arrow200, 192);

        var zone = Assert.Single(zones);
        Assert.Equal(SeamEdge.Right, zone.Edge);

        // 墨迹向右 12px@96（含端点）→ 200% 下 25 物理像素 + 1 安全余量 = 26；
        // 接管带还要加提前量（盖住 16ms 轮询 + 接管执行期间的鼠标位移）。
        Assert.Equal(26, zone.CrossingDistance);
        Assert.Equal(26 + SeamCursorZone.DefaultPreRoll, zone.EnterDistance);
        Assert.Equal(26 + SeamCursorZone.DefaultPreRoll + SeamCursorZone.Hysteresis, zone.ExitDistance);
    }

    [Fact]
    public void 热点进入接管带才接管()
    {
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 381, 2560, 1080), 96) };
        var zones = SeamCursorZones.Compute(Primary, others, Arrow200, 192);

        // 提前量之内（离右缘 30px，尚未越界）→ 也要接管（否则快速移动会漏一帧）。
        Assert.True(SeamCursorZones.ShouldTakeOver(zones, 2880 - 30, 900));

        // 带外（离右缘 30 + 提前量以上）→ 不接管。
        Assert.False(SeamCursorZones.ShouldTakeOver(zones, 2880 - 30 - SeamCursorZone.DefaultPreRoll, 900));

        // 带内（离右缘 10px）→ 接管。
        Assert.True(SeamCursorZones.ShouldTakeOver(zones, 2880 - 10, 900));
    }

    [Fact]
    public void 离开接管带要走出迟滞范围()
    {
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 381, 2560, 1080), 96) };
        var zones = SeamCursorZones.Compute(Primary, others, Arrow200, 192);

        var enter = 26 + SeamCursorZone.DefaultPreRoll;

        // 刚离开接管带（离右缘 enter+1）但还在迟滞内 → 继续接管（不来回闪）。
        Assert.False(SeamCursorZones.ShouldTakeOver(zones, 2880 - enter - 1, 900));
        Assert.True(SeamCursorZones.ShouldKeep(zones, 2880 - enter - 1, 900));

        // 走远到迟滞之外 → 放回系统光标。
        Assert.False(SeamCursorZones.ShouldKeep(zones, 2880 - enter - SeamCursorZone.Hysteresis - 1, 900));
    }

    [Fact]
    public void 接管带只覆盖主屏的竖直范围()
    {
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 381, 2560, 1080), 96) };
        var zones = SeamCursorZones.Compute(Primary, others, Arrow200, 192);

        // 副屏只跟主屏的下半部分相邻 → 主屏顶部那截不接管。
        Assert.False(SeamCursorZones.ShouldTakeOver(zones, 2880 - 5, 10));
        Assert.True(SeamCursorZones.ShouldTakeOver(zones, 2880 - 5, 900));
    }

    [Fact]
    public void 墨迹方向决定是哪条边()
    {
        // 箭头墨迹向左为 0 → 副屏在左边时左侧不产生接管带（图像根本不会越过左接缝）。
        var othersLeft = new[] { new MonitorBounds(new ScreenRect(-2560, 0, 2560, 1080), 96) };
        var zonesLeft = SeamCursorZones.Compute(Primary, othersLeft, Arrow200, 192);

        Assert.Empty(zonesLeft);

        // 换成四边都有墨迹的 I 型 → 左侧就有接管带。
        var zonesIBeam = SeamCursorZones.Compute(Primary, othersLeft, IBeam200, 192);
        var zone = Assert.Single(zonesIBeam);
        Assert.Equal(SeamEdge.Left, zone.Edge);
        Assert.Equal(24, zone.CrossingDistance); // 11px@96（含端点）→ 200% 下 23 物理像素 + 1 余量
        Assert.Equal(24 + SeamCursorZone.DefaultPreRoll, zone.EnterDistance);
    }

    [Fact]
    public void 接缝带按墨迹外扩到相邻段两端外侧()
    {
        // 副屏占主屏右缘 y∈[381,1461]，但箭头墨迹向下伸 40 物理像素 →
        // 热点在 y=350 时墨迹仍能碰到副屏左上角 → 必须在带内；y=330 才碰不到。
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 381, 2560, 1080), 96) };
        var zones = SeamCursorZones.Compute(Primary, others, Arrow200, 192);

        Assert.False(SeamCursorZones.ShouldTakeOver(zones, 2880 - 5, 300));
        Assert.True(SeamCursorZones.ShouldTakeOver(zones, 2880 - 5, 350));
    }

    [Fact]
    public void 没有相邻屏的角落段不在接缝带内()
    {
        // 副屏竖直居中（y∈[381,1461]）→ 主屏右缘的上、下两段没有相邻屏：
        // 那里光标应该能顶到屏幕边缘（2026-11-29 真机验证反馈）。
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 381, 2560, 1080), 96) };
        var zones = SeamCursorZones.Compute(Primary, others, Arrow200, 192);

        Assert.False(SeamCursorZones.ShouldTakeOver(zones, 2880 - 5, 100));
        Assert.False(SeamCursorZones.ShouldTakeOver(zones, 2880 - 5, 1700));
        Assert.False(zones[0].IsInCrossBand(2880 - 5, 100));
        Assert.True(zones[0].IsInCrossBand(2880 - 5, 900));
    }

    [Fact]
    public void 横向带可按提前量外扩()
    {
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 381, 2560, 1080), 96) };
        var zones = SeamCursorZones.Compute(Primary, others, Arrow200, 192);

        // 提前量 = 速度 × 轮询间隔的位移余量：快速贴边滑动时提前进入带，不漏碎片。
        Assert.False(zones[0].IsInCrossBand(2880 - 5, 300, crossLead: 0));
        Assert.True(zones[0].IsInCrossBand(2880 - 5, 300, crossLead: 50));
    }

    [Fact]
    public void 斜着摆的副屏在角落也产生接管带()
    {
        // 副屏完全在主屏右下角之外（y 从 1800 开始）：旧算法判为「无相邻段」→ 角落无保护；
        // 按墨迹外扩后，热点在 y∈[1800−墨迹下延伸, 1800] 时墨迹能碰到它的左上角 → 要接管。
        // 角落同时被右、下两个方向的接管带覆盖（墨迹从两条边都能伸过去）。
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 1800, 1280, 720), 96) };
        var zones = SeamCursorZones.Compute(Primary, others, Arrow200, 192, preRoll: 0);

        Assert.Equal(2, zones.Count); // 右边带 + 下边带

        Assert.True(SeamCursorZones.ShouldTakeOver(zones, 2880 - 5, 1780));
        Assert.False(SeamCursorZones.ShouldTakeOver(zones, 2880 - 5, 1700));
    }
}
