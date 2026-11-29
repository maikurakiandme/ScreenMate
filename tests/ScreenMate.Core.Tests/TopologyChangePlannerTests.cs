using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Tests;

/// <summary>
/// 拓扑变化对账计划器（docs/design/22-topology-change-and-auto-takeover.md）：
/// 副屏插拔 / 换主屏 / 改分辨率的决策矩阵。
/// </summary>
public class TopologyChangePlannerTests
{
    private static readonly ScreenRect PrimaryA = new(0, 0, 1920, 1080);
    private static readonly ScreenRect PrimaryB = new(1920, 0, 2560, 1440);
    private static readonly ScreenRect SecondaryRect = new(1920, 0, 2560, 1440);

    private static DisplayInfo Screen(string id, ScreenRect rect, bool isPrimary = false, int dpi = 96)
        => new(id, id, rect, isPrimary, dpi);

    private static TopologySnapshot Snapshot(ScreenRect primary, params DisplayInfo[] screens)
        => new(primary, screens, screens.FirstOrDefault(s => !s.IsPrimary));

    private static TopologySnapshot SnapshotWithTarget(ScreenRect primary, DisplayInfo? target, params DisplayInfo[] screens)
        => new(primary, screens, target);

    [Fact]
    public void 副屏断开_无条件清理()
    {
        var before = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true), Screen("S", SecondaryRect));
        var after = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true));

        var plan = TopologyChangePlanner.Plan(before, after, TakeoverState.TakeoverActive, autoEnterAllowed: true);

        Assert.True(plan.ForceCleanup);
        Assert.False(plan.Reconfigure);
        Assert.False(plan.TryAutoEnter);
    }

    [Fact]
    public void 本就无副屏时对账也走清理兜底()
    {
        var after = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true));

        var plan = TopologyChangePlanner.Plan(after, after, TakeoverState.Normal, autoEnterAllowed: false);

        Assert.True(plan.ForceCleanup);
        Assert.False(plan.TryAutoEnter);
    }

    [Fact]
    public void 启动即有副屏_允许自动接管()
    {
        var after = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true), Screen("S", SecondaryRect));

        var plan = TopologyChangePlanner.Plan(null, after, TakeoverState.Normal, autoEnterAllowed: true);

        Assert.True(plan.TryAutoEnter);
        Assert.False(plan.ForceCleanup);
    }

    [Fact]
    public void 启动即有副屏_不允许则不动()
    {
        var after = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true), Screen("S", SecondaryRect));

        var plan = TopologyChangePlanner.Plan(null, after, TakeoverState.Normal, autoEnterAllowed: false);

        Assert.False(plan.TryAutoEnter);
        Assert.False(plan.ForceCleanup);
    }

    [Fact]
    public void 正常模式副屏出现_按意图自动接管()
    {
        var before = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true));
        var after = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true), Screen("S", SecondaryRect));

        var allowed = TopologyChangePlanner.Plan(before, after, TakeoverState.Normal, autoEnterAllowed: true);
        var denied = TopologyChangePlanner.Plan(before, after, TakeoverState.Normal, autoEnterAllowed: false);

        Assert.True(allowed.TryAutoEnter);
        Assert.False(denied.TryAutoEnter);
    }

    [Fact]
    public void 正常模式下改分辨率不自动接管()
    {
        // 目标一直在（不是「出现」），只是矩形变了 → 正常模式什么都不做（别把用户拽进接管）。
        var before = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true), Screen("S", SecondaryRect));
        var after = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true), Screen("S", new ScreenRect(1920, 0, 1920, 1080)));

        var plan = TopologyChangePlanner.Plan(before, after, TakeoverState.Normal, autoEnterAllowed: true);

        Assert.False(plan.TryAutoEnter);
        Assert.False(plan.ForceCleanup);
        Assert.False(plan.Reconfigure);
    }

    [Fact]
    public void 接管中换主屏_无缝迁移()
    {
        // 典型场景：系统把外屏设为主屏 → 原副屏变主屏，原主屏变副屏。
        var before = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true), Screen("S", SecondaryRect));
        var after = Snapshot(PrimaryB, Screen("S", SecondaryRect, isPrimary: true), Screen("P", PrimaryA));

        var plan = TopologyChangePlanner.Plan(before, after, TakeoverState.TakeoverActive, autoEnterAllowed: true);

        Assert.True(plan.Reconfigure);
        Assert.False(plan.ForceCleanup);
        Assert.False(plan.TryAutoEnter);
    }

    [Fact]
    public void 接管中副屏矩形或DPI变化_迁移()
    {
        var before = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true), Screen("S", SecondaryRect, dpi: 96));
        var after = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true), Screen("S", SecondaryRect, dpi: 144));

        var plan = TopologyChangePlanner.Plan(before, after, TakeoverState.TakeoverActive, autoEnterAllowed: true);

        Assert.True(plan.Reconfigure);
    }

    [Fact]
    public void 接管中拓扑没变_不动()
    {
        var before = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true), Screen("S", SecondaryRect));
        var after = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true), Screen("S", SecondaryRect));

        var plan = TopologyChangePlanner.Plan(before, after, TakeoverState.TakeoverActive, autoEnterAllowed: true);

        Assert.False(plan.Reconfigure);
        Assert.False(plan.ForceCleanup);
        Assert.False(plan.TryAutoEnter);
    }

    [Fact]
    public void 接管中副屏断开_只清理不迁移()
    {
        var before = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true), Screen("S", SecondaryRect));
        var after = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true));

        var plan = TopologyChangePlanner.Plan(before, after, TakeoverState.TakeoverActive, autoEnterAllowed: true);

        Assert.True(plan.ForceCleanup);
        Assert.False(plan.Reconfigure);
    }

    [Fact]
    public void 换主屏后接管目标换成另一块_迁移()
    {
        // 系统三块屏：接管 S1；用户把 P 设为主屏后 S1 仍是副屏但矩形变了 → 迁移。
        var before = SnapshotWithTarget(PrimaryA, Screen("S1", SecondaryRect),
            Screen("P", PrimaryA, isPrimary: true), Screen("S1", SecondaryRect), Screen("S2", new ScreenRect(0, 1080, 1920, 1080)));
        var after = SnapshotWithTarget(PrimaryB, Screen("S1", new ScreenRect(2560, 0, 2560, 1440)),
            Screen("S1", new ScreenRect(2560, 0, 2560, 1440), isPrimary: true), Screen("S2", new ScreenRect(0, 1080, 1920, 1080)));

        var plan = TopologyChangePlanner.Plan(before, after, TakeoverState.TakeoverActive, autoEnterAllowed: true);

        Assert.True(plan.Reconfigure);
    }

    [Fact]
    public void 降级态副屏恢复_按意图恢复()
    {
        var before = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true));
        var after = Snapshot(PrimaryA, Screen("P", PrimaryA, isPrimary: true), Screen("S", SecondaryRect));

        var allowed = TopologyChangePlanner.Plan(before, after, TakeoverState.TakeoverDegraded, autoEnterAllowed: true);
        var denied = TopologyChangePlanner.Plan(before, after, TakeoverState.TakeoverDegraded, autoEnterAllowed: false);

        Assert.True(allowed.TryAutoEnter);
        Assert.False(denied.TryAutoEnter); // 不接管时由控制器把降级态收场回正常模式。
    }
}
