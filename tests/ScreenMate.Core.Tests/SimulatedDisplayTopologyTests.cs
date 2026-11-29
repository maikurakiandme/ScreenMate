using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Tests;

public class SimulatedDisplayTopologyTests
{
    private sealed class FakeTopology : IDisplayTopology
    {
        public ScreenRect Primary { get; set; } = new(0, 0, 2880, 1800);

        public IReadOnlyList<DisplayInfo> SecondaryScreens { get; set; } = Array.Empty<DisplayInfo>();

        public IReadOnlyList<DisplayInfo> Screens { get; set; } = Array.Empty<DisplayInfo>();

        public int RefreshCount { get; private set; }

        public void Refresh() => RefreshCount++;

        public event EventHandler? Changed
        {
            add { }
            remove { }
        }
    }

    [Fact]
    public void SimulationDisabled_KeepsRealSecondaryScreens()
    {
        var inner = new FakeTopology
        {
            SecondaryScreens = new[] { new DisplayInfo("DISPLAY-2", "副屏", new ScreenRect(2880, 0, 2560, 1080), false) },
        };
        var topology = new SimulatedDisplayTopology(inner);

        Assert.False(topology.SimulationEnabled);
        Assert.True(topology.HasSecondary);
        Assert.Equal(new ScreenRect(2880, 0, 2560, 1080), topology.SecondaryScreens[0].Rect);
    }

    [Fact]
    public void SimulationEnabled_ReplacesSecondaryWithSimulatedAtPrimaryRight()
    {
        var topology = new SimulatedDisplayTopology(new FakeTopology());

        topology.SetSimulation(true);

        Assert.True(topology.SimulationEnabled);
        Assert.True(topology.HasSecondary);
        Assert.Equal(new ScreenRect(2880, 0, 1920, 1080), topology.SecondaryScreens[0].Rect);
        Assert.Equal(new ScreenRect(2880, 0, 1920, 1080), topology.SimulatedSecondary);
    }

    [Fact]
    public void SetSimulation_RaisesChanged_OnlyOnActualChange()
    {
        var topology = new SimulatedDisplayTopology(new FakeTopology());
        var changes = 0;
        topology.Changed += (_, _) => changes++;

        topology.SetSimulation(true);
        topology.SetSimulation(true);
        topology.SetSimulation(false);

        Assert.Equal(2, changes);
    }

    [Fact]
    public void Refresh_RefreshesInner_AndReraisesChanged()
    {
        var inner = new FakeTopology();
        var topology = new SimulatedDisplayTopology(inner);
        var changes = 0;
        topology.Changed += (_, _) => changes++;

        topology.Refresh();

        Assert.Equal(1, inner.RefreshCount);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void SetSimulation_MultipleScreens_AreLaidOutSideBySide()
    {
        var topology = new SimulatedDisplayTopology(new FakeTopology());

        topology.SetSimulation(true, 2);

        Assert.Equal(2, topology.SecondaryScreens.Count);
        Assert.Equal(new ScreenRect(2880, 0, 1920, 1080), topology.SecondaryScreens[0].Rect);
        Assert.Equal(new ScreenRect(4800, 0, 1920, 1080), topology.SecondaryScreens[1].Rect);
        Assert.Equal("SIMULATED-2", topology.SecondaryScreens[1].Id);
    }

    [Fact]
    public void Refresh_RepositionsSimulatedSecondary_WhenPrimaryChanges()
    {
        var inner = new FakeTopology();
        var topology = new SimulatedDisplayTopology(inner);
        topology.SetSimulation(true);

        inner.Primary = new ScreenRect(0, 0, 1920, 1080);
        topology.Refresh();

        Assert.Equal(new ScreenRect(1920, 0, 1920, 1080), topology.SimulatedSecondary);
    }

    [Theory]
    [InlineData("right", 2880, 0)]
    [InlineData("left", -1920, 0)]
    [InlineData("top", 0, -1080)]
    [InlineData("bottom", 0, 1800)]
    [InlineData("topright", 2880, -1080)]
    [InlineData("topleft", -1920, -1080)]
    [InlineData("bottomright", 2880, 1800)]
    [InlineData("bottomleft", -1920, 1800)]
    public void SetSimulation_Side_PlacesSimulatedScreenAtDirection(string side, int x, int y)
    {
        // 主屏 (0,0) 2880x1800；八种摆位（含四角斜接）用来验证任意拼接方向的接缝几何。
        var topology = new SimulatedDisplayTopology(new FakeTopology());

        topology.SetSimulation(true, 1, side);

        Assert.Equal(new ScreenRect(x, y, 1920, 1080), topology.SimulatedSecondary);
    }

    [Fact]
    public void SetSimulation_UnknownSide_FallsBackToRight()
    {
        var topology = new SimulatedDisplayTopology(new FakeTopology());

        topology.SetSimulation(true, 1, "diagonal");

        Assert.Equal(new ScreenRect(2880, 0, 1920, 1080), topology.SimulatedSecondary);
    }

    [Fact]
    public async Task SimulationToggle_DegradesAndRecoversTakeover()
    {
        var topology = new SimulatedDisplayTopology(new FakeTopology());
        var engine = new FakeEngine();
        var controller = new TakeoverController(
            topology,
            engine,
            new FakeTimer(),
            new FakeGuard(),
            new NullLog());

        topology.SetSimulation(true);
        Assert.True(await controller.EnterAsync());
        Assert.Equal(TakeoverState.TakeoverActive, controller.State);
        Assert.Equal(new ScreenRect(2880, 0, 1920, 1080), engine.LastSecondaryScreen);

        // 模拟拔屏：拓扑事件驱动降级（与真实热插拔同一条链路）。
        topology.SetSimulation(false);
        await controller.HandleDisplayLostAsync();
        Assert.Equal(TakeoverState.TakeoverDegraded, controller.State);

        // 模拟插屏：自动恢复接管。
        topology.SetSimulation(true);
        await controller.HandleDisplayRestoredAsync();
        Assert.Equal(TakeoverState.TakeoverActive, controller.State);
    }

    private sealed class FakeEngine : IDisplayEngine
    {
        public bool IsAvailable => true;

        public ScreenRect LastSecondaryScreen { get; private set; }

        public Task EnterTakeoverAsync(TakeoverContext context, CancellationToken cancellationToken = default)
        {
            LastSecondaryScreen = context.SecondaryScreen;
            return Task.CompletedTask;
        }

        public Task ReconfigureAsync(TakeoverContext context, CancellationToken cancellationToken = default)
        {
            LastSecondaryScreen = context.SecondaryScreen;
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

        public Task ExitTakeoverAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeTimer : IPeriodicTimer
    {
        public void Start(TimeSpan interval)
        {
        }

        public void Stop()
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class FakeGuard : ITakeoverWindowGuard
    {
        public void Start()
        {
        }

        public void Stop()
        {
        }
    }

    private sealed class NullLog : ScreenMate.Core.Diagnostics.IAppLog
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
}
