using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Tests;

/// <summary>
/// 兼容引擎的裁剪自检：外部程序动过裁剪时，引擎要能发现、恢复并（节流）上报。
/// 背景与真机实测见 docs/design/10-takeover-robustness.md。
/// </summary>
public class CompatDisplayEngineTests
{
    private static readonly ScreenRect Primary = new(0, 0, 2880, 1800);
    private static readonly ScreenRect Secondary = new(2880, 381, 2560, 1080);

    private sealed class FakeClipper : ICursorClipper
    {
        public ScreenRect? Current { get; set; }

        public int ClipCalls { get; private set; }

        public int ReleaseCalls { get; private set; }

        public bool ClipTo(ScreenRect rect)
        {
            Current = rect;
            ClipCalls++;
            return true;
        }

        public void Release()
        {
            Current = null;
            ReleaseCalls++;
        }

        public ScreenRect? GetCurrentClip() => Current;
    }

    private sealed class FakeSurface : ITakeoverSurface
    {
        public Task ShowAsync(ScreenRect target, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task HideAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static CompatDisplayEngine Create(FakeClipper clipper, List<string> reports, List<string> logs)
        => new(
            clipper,
            new FakeSurface(),
            message => logs.Add(message),
            message => reports.Add(message));

    [Fact]
    public async Task EnterTakeover_ClipsCursorToPrimary()
    {
        var clipper = new FakeClipper();
        var engine = Create(clipper, new(), new());

        await engine.EnterTakeoverAsync(new TakeoverContext(Primary, Secondary));

        Assert.Equal(Primary, clipper.Current);
    }

    [Fact]
    public async Task ExternalTamper_IsDetectedAndClipIsRestored()
    {
        var clipper = new FakeClipper();
        var reports = new List<string>();
        var engine = Create(clipper, reports, new());

        await engine.EnterTakeoverAsync(new TakeoverContext(Primary, Secondary));
        var clipCallsAfterEnter = clipper.ClipCalls;

        // 外部程序把裁剪解除了。
        clipper.Current = null;

        engine.ReassertCursorClip();

        Assert.Equal(Primary, clipper.Current);
        Assert.True(clipper.ClipCalls > clipCallsAfterEnter);
        Assert.Single(reports);
        Assert.Contains("已被解除", reports[0]);
    }

    [Fact]
    public async Task ExternalTamper_IsReportedOnlyOnceWithinThrottleWindow()
    {
        var clipper = new FakeClipper();
        var reports = new List<string>();
        var engine = Create(clipper, reports, new());

        await engine.EnterTakeoverAsync(new TakeoverContext(Primary, Secondary));

        for (var i = 0; i < 5; i++)
        {
            clipper.Current = null;
            engine.ReassertCursorClip();
        }

        Assert.Single(reports);
    }

    [Fact]
    public async Task UntamperedClip_IsNotReported()
    {
        var clipper = new FakeClipper();
        var reports = new List<string>();
        var engine = Create(clipper, reports, new());

        await engine.EnterTakeoverAsync(new TakeoverContext(Primary, Secondary));
        engine.ReassertCursorClip();
        engine.ReassertCursorClip();

        Assert.Empty(reports);
    }

    [Fact]
    public async Task TamperedRect_IsReportedWithItsValue()
    {
        var clipper = new FakeClipper();
        var reports = new List<string>();
        var engine = Create(clipper, reports, new());

        await engine.EnterTakeoverAsync(new TakeoverContext(Primary, Secondary));
        clipper.Current = new ScreenRect(0, 0, 1920, 1080);

        engine.ReassertCursorClip();

        Assert.Single(reports);
        Assert.Contains("被改写", reports[0]);
    }

    [Fact]
    public async Task UnlockedGesture_SuspendsClipAndSkipsReassert()
    {
        var clipper = new FakeClipper();
        var reports = new List<string>();
        var engine = Create(clipper, reports, new());

        await engine.EnterTakeoverAsync(new TakeoverContext(Primary, Secondary));

        engine.SetCursorClipSuspended(true);
        var clipCalls = clipper.ClipCalls;

        engine.ReassertCursorClip();

        Assert.Equal(clipCalls, clipper.ClipCalls);
        Assert.Null(clipper.Current);

        // 重新锁定时立即恢复裁剪。
        engine.SetCursorClipSuspended(false);
        Assert.Equal(Primary, clipper.Current);
    }

    [Fact]
    public async Task ExitTakeover_ReleasesClip()
    {
        var clipper = new FakeClipper();
        var engine = Create(clipper, new(), new());

        await engine.EnterTakeoverAsync(new TakeoverContext(Primary, Secondary));
        await engine.ExitTakeoverAsync();

        Assert.Null(clipper.Current);
    }

    [Fact]
    public void WatchdogInterval_IsShortEnoughToLimitCursorLeakWindow()
    {
        // 真机实测：外部解除裁剪后，光标能跑到副屏的时间 ≈ 看门狗间隔。
        // 1s 间隔意味着近 1 秒的暴露窗口，这里锁死上限。
        Assert.True(
            TakeoverController.WatchdogInterval <= TimeSpan.FromMilliseconds(250),
            $"看门狗间隔 {TakeoverController.WatchdogInterval} 偏长");
    }
}
