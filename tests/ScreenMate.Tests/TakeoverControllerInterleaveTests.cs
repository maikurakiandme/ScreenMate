using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Tests;

/// <summary>
/// 接管编排器的**交错**回归网（2026-12-04）。
///
/// <para><b>要钉住的 bug</b>：<c>EnterAsync</c> 一进来就把状态机置成 Active，然后 <c>await</c> 引擎上屏
/// （容器窗口 → WebView2 初始化，冷启动几百毫秒到几秒）。这个窗口里如果「副屏断开 / 拓扑对账 /
/// 紧急恢复」插进来，它们会先把容器撤掉、定时器停掉、状态打成 Degraded；
/// 随后 EnterAsync 从 await 恢复，<b>照样把看门狗 / 16ms 约束 / 窗口守卫全起来</b>
/// → 光标被裁在主屏、副屏上什么都没有、状态机说「降级」，用户只能按紧急热键。</para>
///
/// <para><b>为什么单测能测到</b>：交错不需要真机 —— 用一个「上屏时卡住、测试说了算」的假引擎
/// 就能把时序固定下来（<see cref="GatedEngine"/>）。</para>
/// </summary>
public class TakeoverControllerInterleaveTests
{
    /// <summary>上屏时卡住的假引擎：EnterTakeoverAsync 要等测试放行。</summary>
    private sealed class GatedEngine : IDisplayEngine
    {
        public TaskCompletionSource EnterGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int EnterCount;

        public int ExitCount;

        public int ReconfigureCount;

        public Task EnterTakeoverAsync(TakeoverContext context, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref EnterCount);
            return EnterGate.Task;
        }

        public Task ReconfigureAsync(TakeoverContext context, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref ReconfigureCount);
            return Task.CompletedTask;
        }

        public void ReassertCursorClip()
        {
        }

        public void ContainCursor()
        {
        }

        public void SetCursorClipSuspended(bool suspended)
        {
        }

        public Task ExitTakeoverAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref ExitCount);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeTimer : IPeriodicTimer
    {
        public bool Running { get; private set; }

        public void Start(TimeSpan interval) => Running = true;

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

    private sealed record Harness(
        TakeoverController Controller,
        GatedEngine Engine,
        FakeTimer Watchdog,
        FakeTimer Containment,
        FakeGuard Guard);

    private static Harness Build()
    {
        var engine = new GatedEngine();
        var watchdog = new FakeTimer();
        var containment = new FakeTimer();
        var guard = new FakeGuard();
        var topology = FakeTopology.WithSecondary(new ScreenRect(1920, 0, 2560, 1440));
        var controller = new TakeoverController(
            topology, engine, watchdog, guard, new NullLog(), null, containment);

        return new Harness(controller, engine, watchdog, containment, guard);
    }

    /// <summary>等到引擎真的被调用（EnterAsync 已经走到 await 上屏那一步）。</summary>
    private static async Task WaitUntilEnteringAsync(GatedEngine engine)
    {
        for (var i = 0; i < 200 && Volatile.Read(ref engine.EnterCount) == 0; i++)
        {
            await Task.Delay(5);
        }

        Assert.Equal(1, Volatile.Read(ref engine.EnterCount));
    }

    /// <summary>
    /// 进入接管卡在上屏时副屏被拔掉：最终状态必须自洽 ——
    /// 状态机是降级态，看门狗 / 硬约束 / 窗口守卫都不许在跑，引擎必须被撤下过。
    /// </summary>
    [Fact]
    public async Task DisplayLostDuringPendingEnter_LeavesNoRunningTimers()
    {
        var h = Build();

        var enter = h.Controller.EnterAsync();
        await WaitUntilEnteringAsync(h.Engine);

        // 上屏还没完成 → 副屏断了。清理必须**排在进入之后**串行执行，而不是插进来。
        // （不断言「lost 还没完成」——那只是实现细节；真正要钉的是下面的终态。）
        var lost = h.Controller.HandleDisplayLostAsync();

        h.Engine.EnterGate.SetResult();
        await enter;
        await lost;

        Assert.Equal(TakeoverState.TakeoverDegraded, h.Controller.State);
        Assert.False(h.Watchdog.Running, "看门狗还在跑：光标会被裁在主屏，而副屏已经没了。");
        Assert.False(h.Containment.Running, "16ms 硬约束还在跑。");
        Assert.False(h.Guard.Running, "窗口守卫还在跑。");
        Assert.True(Volatile.Read(ref h.Engine.ExitCount) >= 1, "引擎没被撤下。");
        Assert.False(h.Controller.IsActive);
    }

    /// <summary>进入接管卡在上屏时用户按了紧急恢复：同样不许留下运行中的定时器。</summary>
    [Fact]
    public async Task EmergencyResetDuringPendingEnter_LeavesNoRunningTimers()
    {
        var h = Build();

        var enter = h.Controller.EnterAsync();
        await WaitUntilEnteringAsync(h.Engine);

        var reset = h.Controller.EmergencyResetAsync();

        h.Engine.EnterGate.SetResult();
        await enter;
        await reset;

        Assert.Equal(TakeoverState.Normal, h.Controller.State);
        Assert.False(h.Watchdog.Running);
        Assert.False(h.Containment.Running);
        Assert.False(h.Guard.Running);
    }

    /// <summary>两个并发进入只允许一个真的上屏（不会把状态机打乱、也不会起两套定时器）。</summary>
    [Fact]
    public async Task ConcurrentEnters_OnlyOneWins()
    {
        var h = Build();

        var first = h.Controller.EnterAsync();
        await WaitUntilEnteringAsync(h.Engine);

        var second = h.Controller.EnterAsync();
        h.Engine.EnterGate.SetResult();

        var results = await Task.WhenAll(first, second);

        Assert.Single(results, ok => ok);
        Assert.Equal(1, Volatile.Read(ref h.Engine.EnterCount));
        Assert.Equal(TakeoverState.TakeoverActive, h.Controller.State);
        Assert.True(h.Watchdog.Running);
    }
}
