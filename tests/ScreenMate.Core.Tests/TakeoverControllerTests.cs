using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Tests;

public class TakeoverControllerTests
{
    private sealed class FakeTopology : IDisplayTopology
    {
        public ScreenRect Primary { get; init; } = new(0, 0, 1920, 1080);

        public IReadOnlyList<ScreenRect> SecondaryScreens { get; init; } = Array.Empty<ScreenRect>();

        public void Refresh()
        {
        }

        public event EventHandler? Changed
        {
            add { }
            remove { }
        }
    }

    private sealed class FakeEngine : IDisplayEngine
    {
        public bool IsAvailable => true;

        public int EnterCount { get; private set; }

        public int ExitCount { get; private set; }

        public int ReassertCount { get; private set; }

        public bool ClipSuspended { get; private set; }

        public bool FailOnEnter { get; init; }

        public Task EnterTakeoverAsync(TakeoverContext context, CancellationToken cancellationToken = default)
        {
            if (FailOnEnter)
            {
                throw new InvalidOperationException("模拟上屏失败");
            }

            EnterCount++;
            return Task.CompletedTask;
        }

        public void ReassertCursorClip() => ReassertCount++;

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

    private static (TakeoverController Controller, FakeEngine Engine, FakeTimer Watchdog, FakeGuard Guard) Build(
        bool hasSecondary = true,
        bool failOnEnter = false)
    {
        var engine = new FakeEngine { FailOnEnter = failOnEnter };
        var watchdog = new FakeTimer();
        var guard = new FakeGuard();
        var topology = new FakeTopology
        {
            SecondaryScreens = hasSecondary ? new[] { new ScreenRect(1920, 0, 2560, 1440) } : Array.Empty<ScreenRect>(),
        };

        var controller = new TakeoverController(topology, engine, watchdog, guard, new NullLog());
        return (controller, engine, watchdog, guard);
    }

    [Fact]
    public async Task Enter_WithoutSecondary_Fails()
    {
        var (controller, engine, _, _) = Build(hasSecondary: false);

        var entered = await controller.EnterAsync();

        Assert.False(entered);
        Assert.Equal(0, engine.EnterCount);
        Assert.Equal(TakeoverState.Normal, controller.State);
    }

    [Fact]
    public async Task Enter_StartsEngineWatchdogAndGuard()
    {
        var (controller, engine, watchdog, guard) = Build();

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
        var (controller, engine, watchdog, guard) = Build();
        await controller.EnterAsync();

        await controller.ExitAsync();

        Assert.Equal(TakeoverState.Normal, controller.State);
        Assert.Equal(1, engine.ExitCount);
        Assert.False(watchdog.Running);
        Assert.False(guard.Running);
    }

    [Fact]
    public async Task EnterFailure_FallsBackToNormal()
    {
        var (controller, engine, watchdog, guard) = Build(failOnEnter: true);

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
        var (controller, engine, watchdog, guard) = Build();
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
        var (controller, engine, _, _) = Build();
        await controller.EnterAsync();

        await controller.EmergencyResetAsync();

        Assert.Equal(TakeoverState.Normal, controller.State);
        Assert.Equal(1, engine.ExitCount);
    }

    [Fact]
    public async Task Toggle_TogglesBetweenStates()
    {
        var (controller, _, _, _) = Build();

        await controller.ToggleAsync();
        Assert.Equal(TakeoverState.TakeoverActive, controller.State);

        await controller.ToggleAsync();
        Assert.Equal(TakeoverState.Normal, controller.State);
    }
}
