using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Tests;

/// <summary>
/// WindowGuardRunner 的调度语义（docs/research/09 补测优先级 #3）：
/// 到点扫一次并搬移越界窗口、Start/Stop 透传定时器、扫描异常兜底不外抛。
/// </summary>
public class WindowGuardRunnerTests
{
    private sealed class FakeTimer : IPeriodicTimer
    {
        public Action? Callback { get; set; }

        public TimeSpan? StartedInterval { get; private set; }

        public int StopCalls { get; private set; }

        public void Start(TimeSpan interval) => StartedInterval = interval;

        public void Stop() => StopCalls++;

        public void Dispose()
        {
        }
    }

    private sealed class StubEnumerator : IWindowEnumerator
    {
        public Func<IReadOnlyList<WindowInfo>> Build { get; set; } = () => Array.Empty<WindowInfo>();

        public IReadOnlyList<WindowInfo> EnumerateTopLevelWindows() => Build();
    }

    private sealed class RecordingMover : IWindowMover
    {
        public List<(nint Handle, ScreenRect Target)> Moves { get; } = new();

        public void Move(nint handle, ScreenRect target) => Moves.Add((handle, target));
    }

    private sealed class RecordingLog : IAppLog
    {
        public List<string> Errors { get; } = new();

        public void Info(string message)
        {
        }

        public void Warn(string message)
        {
        }

        public void Error(string message, Exception? exception = null) => Errors.Add(message);
    }

    private static (WindowGuardRunner Runner, FakeTimer Timer, RecordingMover Mover, RecordingLog Log) Create(
        Func<IReadOnlyList<WindowInfo>> build,
        TimeSpan? interval = null)
    {
        var topology = FakeTopology.WithSecondary(new ScreenRect(1920, 0, 1920, 1080));
        var enumerator = new StubEnumerator { Build = build };
        var mover = new RecordingMover();
        var log = new RecordingLog();
        var guard = new WindowGuard(topology, enumerator, mover, ownProcessId: 100);
        var timer = new FakeTimer();
        var runner = new WindowGuardRunner(guard, log, interval, callback =>
        {
            timer.Callback = callback;
            return timer;
        });
        return (runner, timer, mover, log);
    }

    /// <summary>落在副屏上的「越界」窗口（可见、非最小化、有标题、不是自己进程）。</summary>
    private static WindowInfo StrayWindow(nint handle = 42)
        => new(handle, ProcessId: 200, new ScreenRect(2000, 100, 800, 600), IsVisible: true, IsMinimized: false, HasTitle: true);

    [Fact]
    public void StartStop_ForwardsIntervalToTimer()
    {
        var (runner, timer, _, _) = Create(() => Array.Empty<WindowInfo>());

        runner.Start();
        runner.Stop();

        Assert.Equal(WindowGuardRunner.DefaultInterval, timer.StartedInterval);
        Assert.Equal(1, timer.StopCalls);
    }

    [Fact]
    public void Start_HonorsCustomInterval()
    {
        var interval = TimeSpan.FromMilliseconds(50);
        var (runner, timer, _, _) = Create(() => Array.Empty<WindowInfo>(), interval);

        runner.Start();

        Assert.Equal(interval, timer.StartedInterval);
    }

    [Fact]
    public void TimerCallback_SweepsOnceAndMovesStrayWindowBackToPrimary()
    {
        var (runner, timer, mover, _) = Create(() => new[] { StrayWindow() });
        runner.Start();

        timer.Callback!();

        var (handle, target) = Assert.Single(mover.Moves);
        Assert.Equal((nint)42, handle);
        // ComputeTarget：横向偏移 2000−1920=80 映射到主屏、纵向原样 → (80, 100, 800, 600)。
        Assert.Equal(new ScreenRect(80, 100, 800, 600), target);
    }

    [Fact]
    public void Sweep_ReturnsMovedCount()
    {
        var (runner, _, mover, _) = Create(() => new[] { StrayWindow(1), StrayWindow(2) });

        Assert.Equal(2, runner.Sweep());
        Assert.Equal(2, mover.Moves.Count);
    }

    [Fact]
    public void Sweep_ExceptionIsCaughtAndLogged()
    {
        var (runner, _, mover, log) = Create(() => throw new InvalidOperationException("枚举炸了"));

        Assert.Equal(0, runner.Sweep());
        Assert.Empty(mover.Moves);
        Assert.Contains(log.Errors, e => e.Contains("窗口守卫扫描失败"));
    }
}

/// <summary>真实定时器（System.Threading.Timer 封装）的冒烟：会到点、能停。</summary>
public class SystemPeriodicTimerTests
{
    [Fact]
    public async Task Start_FiresCallbackPeriodically_StopHaltsTicks()
    {
        var ticks = 0;
        using var timer = new SystemPeriodicTimer(() => Interlocked.Increment(ref ticks));

        timer.Start(TimeSpan.FromMilliseconds(20));
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (Volatile.Read(ref ticks) < 2 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.True(Volatile.Read(ref ticks) >= 2, "定时器 5 秒内没有触发两次");

        timer.Stop();
        var frozen = Volatile.Read(ref ticks);
        await Task.Delay(300); // 15 个间隔，足够把在途 tick 跑完
        Assert.True(Volatile.Read(ref ticks) - frozen <= 1, "Stop 后仍在出新 tick");
    }
}
