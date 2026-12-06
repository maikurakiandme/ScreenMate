using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Tests;

/// <summary>
/// 接缝裁剪计划器（docs/design/21-seam-clipped-cursor.md）。
///
/// 核心命题（不变式）：任何一帧被画出来的光标墨迹都不越过接缝。
/// - 位图侧：裁剪深度 ≤ 热点距接缝距离 − 1 − 安全余量（floor 步长量化，宁深勿浅）；
/// - 位置侧：内缩 ≥ 正在绘制的墨迹（含替换传播窗口内的旧图）；
/// - 替换永远不生效时 → 内缩停在全墨迹值 = 自动等价于保守模式，不裸奔。
/// </summary>
public class SeamClipPlannerTests
{
    private static readonly ScreenRect Primary = new(0, 0, 2880, 1800);
    private static readonly ScreenRect Secondary = new(2880, 381, 2560, 1080);
    private static readonly MonitorBounds SecondaryMonitor = new(Secondary, 96);

    /// <summary>箭头墨迹（物理、含端点、带余量）：右 26、下 40。</summary>
    private static readonly CursorBoundary.Ink ArrowInk = CursorBoundary.GetInk(
        new CursorMetrics(32, 32, 0, 0, 96, InkRight: 12, InkDown: 19), 192);

    private static IReadOnlyList<SeamCursorZone> Zones
        => SeamCursorZones.Compute(
            Primary, new[] { SecondaryMonitor }, new CursorMetrics(32, 32, 0, 0, 96, InkRight: 12, InkDown: 19), 192,
            SeamClipPlanner.EngageMargin);

    private static SeamClipTick Tick(
        int x,
        CursorClipDepth? safe = null,
        int? rawX = null,
        bool inputActive = false,
        int y = 900,
        bool cursorVisible = true)
    {
        return new SeamClipTick(x, y, rawX, y, inputActive, ArrowInk, safe ?? CursorClipDepth.None, Zones, 0, cursorVisible);
    }

    [Fact]
    public void 带外不裁剪且按全墨迹内缩()
    {
        var planner = new SeamClipPlanner();

        var plan = planner.Tick(Tick(1000));

        Assert.False(plan.Engaged);
        Assert.True(plan.TargetDepth.IsNone);
        Assert.Equal(ArrowInk.Right, plan.EffectiveInk.Right);
    }

    [Fact]
    public void 进带后裁剪深度按floor量化且不深于安全距离()
    {
        var planner = new SeamClipPlanner();

        // d = 30：预算 = 30 − 1 − 2 = 27 → floor 到 4 的倍数 = 24。
        var plan = planner.Tick(Tick(Primary.Right - 30, rawX: Primary.Right - 30));

        Assert.True(plan.Engaged);
        Assert.Equal(24, plan.TargetDepth.Right);

        // 不变量：深度 ≤ d − 1 − 余量。
        Assert.True(plan.TargetDepth.Right <= 30 - 1 - SeamClipPlanner.SafetyMargin);
    }

    [Fact]
    public void 手顶到接缝时深度收缩到0()
    {
        var planner = new SeamClipPlanner();

        // 钳制位置在 26px 外，但原始坐标已顶到接缝 → 深度直接对准意图 = 0。
        var plan = planner.Tick(Tick(Primary.Right - 26, safe: CursorClipDepth.None, rawX: Primary.Right));

        Assert.True(plan.Engaged);
        Assert.Equal(0, plan.TargetDepth.Right);
    }

    [Fact]
    public void 传播窗口内内缩不小于旧图墨迹()
    {
        var planner = new SeamClipPlanner();

        // 旧图（深度 24）可能还在画 → 内缩必须盖住它，不因新目标（0）而放松。
        var plan = planner.Tick(Tick(Primary.Right - 26, safe: new CursorClipDepth(24, -1, -1, -1), rawX: Primary.Right));

        Assert.Equal(0, plan.TargetDepth.Right);
        Assert.Equal(24 + SeamClipPlanner.SafetyMargin, plan.EffectiveInk.Right);
    }

    [Fact]
    public void 旧图是原图时内缩停在全墨迹()
    {
        var planner = new SeamClipPlanner();

        // SafeDepth=None = 传播窗口内可能还在画原图 → 内缩 = 全墨迹（不裸奔）。
        var plan = planner.Tick(Tick(Primary.Right - 26, safe: CursorClipDepth.None, rawX: Primary.Right));

        Assert.Equal(ArrowInk.Right, plan.EffectiveInk.Right);
    }

    [Fact]
    public void 裁剪已生效时内缩放松到深度加余量()
    {
        var planner = new SeamClipPlanner();

        var plan = planner.Tick(Tick(Primary.Right - 26, safe: new CursorClipDepth(0, -1, -1, -1), rawX: Primary.Right));

        Assert.Equal(SeamClipPlanner.SafetyMargin, plan.EffectiveInk.Right);
    }

    [Fact]
    public void 进出带迟滞_进带窄出带宽()
    {
        var planner = new SeamClipPlanner();

        // 进带：d ≤ 墨迹 26 + 提前量 6 = 32。
        Assert.False(planner.Tick(Tick(Primary.Right - 40)).Engaged);
        Assert.True(planner.Tick(Tick(Primary.Right - 30)).Engaged);

        // 出带要多退一截（+64 迟滞）→ 35 还在带内。
        Assert.True(planner.Tick(Tick(Primary.Right - 35)).Engaged);
        Assert.False(planner.Tick(Tick(Primary.Right - 120)).Engaged);
    }

    [Fact]
    public void 无原始坐标时按住顶线逐级加深()
    {
        var planner = new SeamClipPlanner();

        // 第一轮：d=26 → 目标 20（floor(23/4)*4）。
        var first = planner.Tick(Tick(Primary.Right - 26));
        Assert.Equal(20, first.TargetDepth.Right);

        // 位置不动 + 持续输入（按住顶线）→ 每轮加深一级。
        var second = planner.Tick(Tick(Primary.Right - 26, inputActive: true));
        Assert.True(second.TargetDepth.Right < first.TargetDepth.Right);
    }

    [Fact]
    public void 手离开鼠标时不加深_否则停在原地的光标会被越裁越秃()
    {
        var planner = new SeamClipPlanner();

        var first = planner.Tick(Tick(Primary.Right - 26));
        var second = planner.Tick(Tick(Primary.Right - 26, inputActive: false));
        var third = planner.Tick(Tick(Primary.Right - 26, inputActive: false));

        Assert.Equal(first.TargetDepth.Right, second.TargetDepth.Right);
        Assert.Equal(first.TargetDepth.Right, third.TargetDepth.Right);
    }

    [Fact]
    public void 没有接缝的方向不裁剪()
    {
        var planner = new SeamClipPlanner();

        var plan = planner.Tick(Tick(Primary.Right - 30, rawX: Primary.Right - 30));

        Assert.True(plan.TargetDepth.Left < 0);
        Assert.True(plan.TargetDepth.Top < 0);
        Assert.True(plan.TargetDepth.Bottom < 0);
    }

    [Theory]
    [InlineData(2880 - 40)]
    [InlineData(2880 - 30)]
    [InlineData(2880 - 27)]
    [InlineData(2880 - 26)]
    [InlineData(2880 - 3)]
    [InlineData(2879)]
    [InlineData(2880)]
    [InlineData(3000)] // 手推过头（原始坐标越界）
    public void 不变式扫描_任何距离下画出的墨迹都不越界(int rawX)
    {
        var planner = new SeamClipPlanner();

        // 第一轮：原图可能还在画（传播窗口）；第二轮：裁剪变体已生效。
        var first = planner.Tick(Tick(Primary.Right - 26, rawX: rawX));
        if (!first.Engaged)
        {
            return;
        }

        var applied = first.TargetDepth.IsNone ? CursorClipDepth.None : first.TargetDepth;
        var plan = planner.Tick(Tick(Primary.Right - 26, safe: applied, rawX: rawX));

        // 位置侧：钳制后热点最远到 rect 右缘 − 1；内缩 = EffectiveInk。
        var maxHotspot = Primary.Right - plan.EffectiveInk.Right - 1;

        // 画出的墨迹 = 变体深度 + 余量（已生效）；未裁剪时 = 全墨迹。
        var drawn = plan.TargetDepth.Right < 0
            ? ArrowInk.Right
            : plan.TargetDepth.Right + SeamClipPlanner.SafetyMargin;

        Assert.True(
            maxHotspot + drawn <= Primary.Right - 1,
            $"rawX={rawX} 时不变式被破坏：热点 {maxHotspot} + 墨迹 {drawn} 越过接缝 {Primary.Right}");
    }

    [Fact]
    public void 光标不可见时位置内缩为零_死区消失()
    {
        var planner = new SeamClipPlanner();

        var plan = planner.Tick(Tick(Primary.Right - 26, cursorVisible: false));

        Assert.True(plan.Engaged);
        Assert.Equal(0, plan.EffectiveInk.Right);
        Assert.Equal(0, plan.EffectiveInk.Left);
        Assert.Equal(0, plan.EffectiveInk.Up);
        Assert.Equal(0, plan.EffectiveInk.Down);
    }

    [Fact]
    public void 光标可见时位置内缩照旧()
    {
        var planner = new SeamClipPlanner();

        var plan = planner.Tick(Tick(Primary.Right - 26));

        Assert.True(plan.EffectiveInk.Right > 0);
    }
}
