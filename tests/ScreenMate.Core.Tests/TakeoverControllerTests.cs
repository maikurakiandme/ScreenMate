using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Tests;

public class TakeoverControllerTests
{
    private sealed class FakeEngine : IDisplayEngine
    {
        public bool IsAvailable => true;

        public int EnterCount { get; private set; }

        public int ExitCount { get; private set; }

        public int ReconfigureCount { get; private set; }

        public TakeoverContext? LastContext { get; private set; }

        public int ReassertCount { get; private set; }

        public int ContainCount { get; private set; }

        public bool ClipSuspended { get; private set; }

        public bool FailOnEnter { get; init; }

        public bool FailOnReconfigure { get; init; }

        public Task EnterTakeoverAsync(TakeoverContext context, CancellationToken cancellationToken = default)
        {
            if (FailOnEnter)
            {
                throw new InvalidOperationException("模拟上屏失败");
            }

            EnterCount++;
            LastContext = context;
            return Task.CompletedTask;
        }

        public Task ReconfigureAsync(TakeoverContext context, CancellationToken cancellationToken = default)
        {
            if (FailOnReconfigure)
            {
                throw new InvalidOperationException("模拟迁移失败");
            }

            ReconfigureCount++;
            LastContext = context;
            return Task.CompletedTask;
        }

        public void ReassertCursorClip() => ReassertCount++;

        public void ContainCursor() => ContainCount++;

        public void SetCursorClipSuspended(bool suspended) => ClipSuspended = suspended;

        public Task ExitTakeoverAsync(CancellationToken cancellationToken = default)
        {
            ExitCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeTimer : IPeriodicTimer
    {
        public bool Running { get; private set; }

        public TimeSpan Interval { get; private set; }

        public void Start(TimeSpan interval)
        {
            Running = true;
            Interval = interval;
        }

        public void Stop() => Running = false;

        public void Dispose()
        {
        }
    }

    private sealed class FakeGuard : ITakeoverWindowGuard
    {
        public bool Running { get; private set; }

        public void Start() => Running = true;

        public void Stop() => Running = false;
    }

    private sealed class NullLog : Core.Diagnostics.IAppLog
    {
        public void Info(string message)
        {
        }

        public void Warn(string message)
        {
        }

        public void Error(string message, Exception? exception = null)
        {
        }
    }

    /// <summary>自动接管策略探针：记录意图写入，测试「记忆态」语义。</summary>
    private sealed class PolicyProbe
    {
        public bool Intent { get; set; }

        public bool Force { get; set; }

        public List<bool> Writes { get; } = new();

        public TakeoverAutoPolicy Build() => new(
            () => Intent,
            v =>
            {
                Intent = v;
                Writes.Add(v);
            },
            () => Force);
    }

    private sealed record Harness(
        TakeoverController Controller,
        FakeEngine Engine,
        FakeTimer Watchdog,
        FakeTimer Containment,
        FakeGuard Guard,
        FakeTopology Topology,
        PolicyProbe Policy);

    private static Harness BuildHarness(
        bool hasSecondary = true,
        bool failOnEnter = false,
        bool failOnReconfigure = false,
        PolicyProbe? policy = null,
        FakeTopology? topology = null)
    {
        var probe = policy ?? new PolicyProbe();
        var engine = new FakeEngine { FailOnEnter = failOnEnter, FailOnReconfigure = failOnReconfigure };
        var watchdog = new FakeTimer();
        var containment = new FakeTimer();
        var guard = new FakeGuard();
        topology ??= hasSecondary
            ? FakeTopology.WithSecondary(new ScreenRect(1920, 0, 2560, 1440))
            : new FakeTopology();

        var controller = new TakeoverController(topology, engine, watchdog, guard, new NullLog(), null, containment, probe.Build());
        return new Harness(controller, engine, watchdog, containment, guard, topology, probe);
    }

    private static (TakeoverController Controller, FakeEngine Engine, FakeTimer Watchdog, FakeTimer Containment, FakeGuard Guard) Build(
        bool hasSecondary = true,
        bool failOnEnter = false)
    {
        var h = BuildHarness(hasSecondary, failOnEnter);
        return (h.Controller, h.Engine, h.Watchdog, h.Containment, h.Guard);
    }

    [Fact]
    public async Task Enter_WithoutSecondary_Fails()
    {
        var (controller, engine, _, _, _) = Build(hasSecondary: false);

        var entered = await controller.EnterAsync();

        Assert.False(entered);
        Assert.Equal(0, engine.EnterCount);
        Assert.Equal(TakeoverState.Normal, controller.State);
    }

    [Fact]
    public async Task Enter_StartsEngineWatchdogAndGuard()
    {
        var (controller, engine, watchdog, _, guard) = Build();

        var entered = await controller.EnterAsync();

        Assert.True(entered);
        Assert.Equal(TakeoverState.TakeoverActive, controller.State);
        Assert.Equal(1, engine.EnterCount);
        Assert.True(watchdog.Running);
        Assert.True(guard.Running);
    }

    [Fact]
    public async Task Exit_StopsWatchdogAndGuardAndReleasesEngine()
    {
        var (controller, engine, watchdog, _, guard) = Build();
        await controller.EnterAsync();

        await controller.ExitAsync();

        Assert.Equal(TakeoverState.Normal, controller.State);
        Assert.Equal(1, engine.ExitCount);
        Assert.False(watchdog.Running);
        Assert.False(guard.Running);
    }

    [Fact]
    public async Task Enter_StartsContainmentTimer_AndExitStopsIt()
    {
        var (controller, _, _, containment, _) = Build();

        await controller.EnterAsync();

        // 光标硬约束必须跟接管同生共死：接管中一直转，退出就停。
        Assert.True(containment.Running);
        Assert.Equal(TakeoverController.ContainmentInterval, containment.Interval);

        await controller.ExitAsync();

        Assert.False(containment.Running);
    }

    [Fact]
    public async Task EnterFailure_FallsBackToNormal()
    {
        var (controller, engine, watchdog, _, guard) = Build(failOnEnter: true);

        var entered = await controller.EnterAsync();

        Assert.False(entered);
        Assert.Equal(TakeoverState.Normal, controller.State);
        Assert.False(watchdog.Running);
        Assert.False(guard.Running);
        Assert.Equal(1, engine.ExitCount);
    }

    [Fact]
    public async Task DisplayLost_EntersDegradedAndReleasesResources()
    {
        var (controller, engine, watchdog, _, guard) = Build();
        await controller.EnterAsync();

        await controller.HandleDisplayLostAsync();

        Assert.Equal(TakeoverState.TakeoverDegraded, controller.State);
        Assert.Equal(1, engine.ExitCount);
        Assert.False(watchdog.Running);
        Assert.False(guard.Running);
    }

    [Fact]
    public async Task EmergencyReset_ForcesNormalFromActive()
    {
        var (controller, engine, _, _, _) = Build();
        await controller.EnterAsync();

        await controller.EmergencyResetAsync();

        Assert.Equal(TakeoverState.Normal, controller.State);
        Assert.Equal(1, engine.ExitCount);
    }

    [Fact]
    public async Task Toggle_TogglesBetweenStates()
    {
        var (controller, _, _, _, _) = Build();

        await controller.ToggleAsync();
        Assert.Equal(TakeoverState.TakeoverActive, controller.State);

        await controller.ToggleAsync();
        Assert.Equal(TakeoverState.Normal, controller.State);
    }

    // ── 拓扑对账 / 残留修复 / 自动接管（docs/design/22-topology-change-and-auto-takeover.md）──

    [Fact]
    public async Task 拔屏清理_状态机不认账也撤场()
    {
        // 从未进入接管（DisplayLost 事件会被状态机拒绝）也必须清场——残留修复的核心断言。
        var h = BuildHarness();

        var transitioned = await h.Controller.HandleDisplayLostAsync();

        Assert.False(transitioned);
        Assert.Equal(1, h.Engine.ExitCount); // 无条件撤容器 + 解除裁剪
        Assert.Equal(TakeoverState.Normal, h.Controller.State);
    }

    [Fact]
    public async Task 拔屏清理_降级态重复拔屏也清场()
    {
        var h = BuildHarness();
        await h.Controller.EnterAsync();
        await h.Controller.HandleDisplayLostAsync();

        var transitioned = await h.Controller.HandleDisplayLostAsync();

        Assert.False(transitioned);
        Assert.Equal(2, h.Engine.ExitCount);
        Assert.Equal(TakeoverState.TakeoverDegraded, h.Controller.State);
    }

    [Fact]
    public async Task 拔屏保持记忆意图_手动退出清除意图()
    {
        var h = BuildHarness();
        await h.Controller.EnterAsync();
        Assert.True(h.Policy.Intent);

        await h.Controller.HandleDisplayLostAsync();
        Assert.True(h.Policy.Intent); // 被动断开不是「用户想退出」

        await h.Controller.ToggleAsync(); // 降级态切回正常 = 用户主动收场
        Assert.False(h.Policy.Intent);
    }

    [Fact]
    public async Task 紧急恢复清除记忆意图()
    {
        var h = BuildHarness();
        await h.Controller.EnterAsync();

        await h.Controller.EmergencyResetAsync();

        Assert.False(h.Policy.Intent);
    }

    [Fact]
    public async Task 对账_副屏出现且有意图_自动接管()
    {
        var h = BuildHarness(hasSecondary: false);
        h.Policy.Intent = true;
        var before = TopologySnapshot.Capture(h.Topology);
        h.Topology.SecondaryScreens = FakeTopology.WithSecondary(new ScreenRect(1920, 0, 2560, 1440)).SecondaryScreens;

        var result = await h.Controller.ReconcileTopologyAsync(before, TopologySnapshot.Capture(h.Topology));

        Assert.True(result.AutoEntered);
        Assert.True(result.Success);
        Assert.Equal(TakeoverState.TakeoverActive, h.Controller.State);
        Assert.Equal(1, h.Engine.EnterCount);
    }

    [Fact]
    public async Task 对账_副屏出现但无意图_不接管()
    {
        var h = BuildHarness(hasSecondary: false);
        var before = TopologySnapshot.Capture(h.Topology);
        h.Topology.SecondaryScreens = FakeTopology.WithSecondary(new ScreenRect(1920, 0, 2560, 1440)).SecondaryScreens;

        var result = await h.Controller.ReconcileTopologyAsync(before, TopologySnapshot.Capture(h.Topology));

        Assert.False(result.AutoEntered);
        Assert.Equal(TakeoverState.Normal, h.Controller.State);
        Assert.Equal(0, h.Engine.EnterCount);
    }

    [Fact]
    public async Task 对账_强制开关覆盖记忆意图()
    {
        var h = BuildHarness(hasSecondary: false);
        h.Policy.Force = true;
        var before = TopologySnapshot.Capture(h.Topology);
        h.Topology.SecondaryScreens = FakeTopology.WithSecondary(new ScreenRect(1920, 0, 2560, 1440)).SecondaryScreens;

        var result = await h.Controller.ReconcileTopologyAsync(before, TopologySnapshot.Capture(h.Topology));

        Assert.True(result.AutoEntered);
        Assert.Equal(TakeoverState.TakeoverActive, h.Controller.State);
    }

    [Fact]
    public async Task 启动对账_插着屏且意图true_自动接管()
    {
        var h = BuildHarness();
        h.Policy.Intent = true;

        var result = await h.Controller.ReconcileTopologyAsync(null, TopologySnapshot.Capture(h.Topology));

        Assert.True(result.AutoEntered);
        Assert.Equal(TakeoverState.TakeoverActive, h.Controller.State);
    }

    [Fact]
    public async Task 对账_接管中换主屏_无缝迁移()
    {
        var h = BuildHarness();
        await h.Controller.EnterAsync();
        var before = TopologySnapshot.Capture(h.Topology);

        // 系统把副屏设为主屏：原副屏变主屏，原主屏变副屏。
        var oldPrimary = new ScreenRect(0, 0, 1920, 1080);
        var oldSecondary = new ScreenRect(1920, 0, 2560, 1440);
        h.Topology.Primary = oldSecondary;
        h.Topology.SecondaryScreens = new[]
        {
            new DisplayInfo("DISPLAY-1", "副屏 1", oldPrimary, IsPrimary: false),
        };

        var result = await h.Controller.ReconcileTopologyAsync(before, TopologySnapshot.Capture(h.Topology));

        Assert.True(result.Success);
        Assert.Equal(TakeoverState.TakeoverActive, h.Controller.State);
        Assert.Equal(1, h.Engine.ReconfigureCount);
        Assert.Equal(0, h.Engine.ExitCount); // 无缝：不退出接管
        Assert.Equal(oldSecondary, h.Engine.LastContext!.PrimaryScreen);
        Assert.Equal(oldPrimary, h.Engine.LastContext!.SecondaryScreen);
    }

    [Fact]
    public async Task 对账_迁移失败_回退正常模式()
    {
        var h = BuildHarness(failOnReconfigure: true);
        await h.Controller.EnterAsync();
        var before = TopologySnapshot.Capture(h.Topology);
        h.Topology.Primary = new ScreenRect(2560, 0, 1920, 1080);

        var result = await h.Controller.ReconcileTopologyAsync(before, TopologySnapshot.Capture(h.Topology));

        Assert.False(result.Success);
        Assert.NotNull(result.Error);
        Assert.Equal(TakeoverState.Normal, h.Controller.State);
        Assert.Equal(1, h.Engine.ExitCount); // 失败 → 干净退出，不裸奔
    }

    [Fact]
    public async Task 对账_降级态副屏恢复_按意图自动恢复()
    {
        var h = BuildHarness();
        await h.Controller.EnterAsync();
        await h.Controller.HandleDisplayLostAsync();
        Assert.Equal(TakeoverState.TakeoverDegraded, h.Controller.State);

        // 拔掉后（无目标）→ 插回（有目标）。
        var noTarget = new TopologySnapshot(h.Topology.Primary, Array.Empty<DisplayInfo>(), null);
        var withTarget = TopologySnapshot.Capture(h.Topology);

        var result = await h.Controller.ReconcileTopologyAsync(noTarget, withTarget);

        Assert.True(result.AutoEntered);
        Assert.Equal(TakeoverState.TakeoverActive, h.Controller.State);
        Assert.Equal(2, h.Engine.EnterCount);
    }

    [Fact]
    public async Task 对账_降级态副屏恢复但意图false_收场回正常模式()
    {
        var h = BuildHarness();
        await h.Controller.EnterAsync();
        await h.Controller.HandleDisplayLostAsync();
        h.Policy.Intent = false; // 极端情形：意图被清掉了

        var noTarget = new TopologySnapshot(h.Topology.Primary, Array.Empty<DisplayInfo>(), null);

        var result = await h.Controller.ReconcileTopologyAsync(noTarget, TopologySnapshot.Capture(h.Topology));

        Assert.False(result.AutoEntered);
        Assert.Equal(TakeoverState.Normal, h.Controller.State);
        Assert.Equal(1, h.Engine.EnterCount); // 不重新接管
    }
}
