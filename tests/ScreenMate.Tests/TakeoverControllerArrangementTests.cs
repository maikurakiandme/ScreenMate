using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Tests;

/// <summary>
/// 「无接缝布局」与接管控制器的接线测试（docs/design/37）。
///
/// 核心不变式：
/// ① **进入接管前**必须先应用无接缝布局（之后的容器定位 / 接缝带 / 裁剪矩形全按新矩形算）；
/// ② **退出接管后**必须还原（任何退出路径，含失败回滚与拔屏）；
/// ③ 应用失败**不阻塞接管**（继续用现有接缝防护）。
/// </summary>
public class TakeoverControllerArrangementTests
{
    private sealed class FakeEngine : IDisplayEngine
    {
        public int EnterCount { get; private set; }

        public int ExitCount { get; private set; }

        public TakeoverContext? LastContext { get; private set; }

        public bool FailOnEnter { get; init; }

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
            LastContext = context;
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
            ExitCount++;
            return Task.CompletedTask;
        }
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

    private sealed class NullLog : IAppLog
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

    /// <summary>无接缝布局探针：记录调用，并可选择「应用失败」或「挪到指定位置」。</summary>
    private sealed class ArrangementProbe : IDisplayArrangement
    {
        private readonly FakeTopology _topology;
        private readonly ScreenRect _target;

        public ArrangementProbe(FakeTopology topology, ScreenRect target)
        {
            _topology = topology;
            _target = target;
        }

        public int ApplyCount { get; private set; }

        public int RestoreCount { get; private set; }

        public bool AppliedBeforeEngineEnter { get; set; }

        public bool FailApply { get; init; }

        public bool IsApplied { get; private set; }

        public bool TryApplySeamFree(
            ScreenRect primary,
            string secondaryId,
            ScreenRect secondaryRect,
            out ScreenRect applied)
        {
            ApplyCount++;
            applied = secondaryRect;

            if (FailApply)
            {
                return false;
            }

            // 模拟真实实现：挪完重新枚举拓扑（副屏矩形变了）。
            _topology.SecondaryScreens = new[]
            {
                new DisplayInfo(secondaryId, "副屏", _target, IsPrimary: false),
            };
            _topology.Screens = new[]
            {
                new DisplayInfo("PRIMARY", "主屏", _topology.Primary, IsPrimary: true),
                new DisplayInfo(secondaryId, "副屏", _target, IsPrimary: false),
            };

            IsApplied = true;
            return true;
        }

        public void Restore()
        {
            RestoreCount++;
            IsApplied = false;
        }
    }

    private static (TakeoverController Controller, FakeEngine Engine, ArrangementProbe Arrangement, FakeTopology Topology)
        Build(bool failApply = false, bool failOnEnter = false)
    {
        var topology = new FakeTopology
        {
            Primary = new ScreenRect(0, 0, 2880, 1800),
            SecondaryScreens = new[]
            {
                new DisplayInfo("DISPLAY-6", "副屏", new ScreenRect(2880, 348, 2560, 1080), IsPrimary: false),
            },
        };
        topology.Screens = new[]
        {
            new DisplayInfo("DISPLAY-1", "主屏", topology.Primary, IsPrimary: true),
            topology.SecondaryScreens[0],
        };

        var arrangement = new ArrangementProbe(topology, new ScreenRect(2880, -1080, 2560, 1080))
        {
            FailApply = failApply,
        };

        var engine = new FakeEngine { FailOnEnter = failOnEnter };
        var controller = new TakeoverController(
            topology,
            engine,
            new FakeTimer(),
            new FakeGuard(),
            new NullLog(),
            null,
            new FakeTimer(),
            null,
            arrangement);

        return (controller, engine, arrangement, topology);
    }

    [Fact]
    public async Task 进入接管前_先应用无接缝布局()
    {
        var (controller, engine, arrangement, _) = Build();

        var entered = await controller.EnterAsync();

        Assert.True(entered);
        Assert.Equal(1, arrangement.ApplyCount);

        // 引擎拿到的上下文必须是**挪完之后**的副屏矩形。
        Assert.NotNull(engine.LastContext);
        Assert.Equal(new ScreenRect(2880, -1080, 2560, 1080), engine.LastContext!.SecondaryScreen);
    }

    [Fact]
    public async Task 退出接管后_还原显示布局()
    {
        var (controller, _, arrangement, _) = Build();
        await controller.EnterAsync();

        await controller.ExitAsync();

        Assert.Equal(1, arrangement.RestoreCount);
        Assert.False(arrangement.IsApplied);
    }

    [Fact]
    public async Task 进入失败回滚_也要还原显示布局()
    {
        var (controller, engine, arrangement, _) = Build(failOnEnter: true);

        var entered = await controller.EnterAsync();

        Assert.False(entered);
        Assert.Equal(1, arrangement.ApplyCount);
        Assert.Equal(1, arrangement.RestoreCount);
        Assert.Equal(1, engine.ExitCount);
    }

    [Fact]
    public async Task 应用无接缝布局失败_不阻塞接管()
    {
        var (controller, engine, arrangement, _) = Build(failApply: true);

        var entered = await controller.EnterAsync();

        Assert.True(entered);
        Assert.Equal(1, arrangement.ApplyCount);
        Assert.Equal(1, engine.EnterCount);

        // 没挪动 → 引擎拿到的仍是原矩形（继续用现有接缝防护）。
        Assert.Equal(new ScreenRect(2880, 348, 2560, 1080), engine.LastContext!.SecondaryScreen);
    }

    [Fact]
    public async Task 紧急恢复_也要还原显示布局()
    {
        var (controller, _, arrangement, _) = Build();
        await controller.EnterAsync();

        await controller.EmergencyResetAsync();

        Assert.Equal(1, arrangement.RestoreCount);
    }

    [Fact]
    public async Task 重复进入_不会重复应用()
    {
        var (controller, _, arrangement, _) = Build();

        await controller.EnterAsync();
        var second = await controller.EnterAsync();

        Assert.False(second);
        Assert.Equal(1, arrangement.ApplyCount);
    }
}
