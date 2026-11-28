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

        /// <summary>当前光标位置（测试里手动摆）。</summary>
        public int CursorX { get; set; }

        public int CursorY { get; set; }

        /// <summary>拉回光标的位置记录（最后一次）。</summary>
        public (int X, int Y)? LastMove { get; private set; }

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

        public bool TryGetCursorPosition(out int x, out int y)
        {
            x = CursorX;
            y = CursorY;
            return true;
        }

        public bool MoveCursorTo(int x, int y)
        {
            CursorX = x;
            CursorY = y;
            LastMove = (x, y);
            return true;
        }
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
    public async Task ClipResetToWholeDesktopByWindows_IsNotReportedAsTampering()
    {
        var clipper = new FakeClipper();
        var reports = new List<string>();
        var engine = Create(clipper, reports, new());

        await engine.EnterTakeoverAsync(new TakeoverContext(Primary, Secondary));

        // Windows 切换前台窗口时会把裁剪重置为整个虚拟桌面（良性行为），静默恢复即可。
        clipper.Current = new ScreenRect(0, 0, 5440, 1800);
        engine.ReassertCursorClip();

        Assert.Equal(Primary, clipper.Current);
        Assert.Empty(reports);
    }

    [Fact]
    public async Task ContainCursor_RestoresClipSilentlyOnWindowsFocusChange()
    {
        var clipper = new FakeClipper();
        var reports = new List<string>();
        var engine = Create(clipper, reports, new());

        await engine.EnterTakeoverAsync(new TakeoverContext(Primary, Secondary));

        clipper.Current = new ScreenRect(0, 0, 5440, 1800);
        engine.ContainCursor();

        Assert.Equal(Primary, clipper.Current);
        Assert.Empty(reports);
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

    [Fact]
    public void ContainmentInterval_IsTightEnoughToHideTheLeak()
    {
        // 真机实测（2026-11-28）：Windows 切换前台窗口时会清掉裁剪矩形，
        // 只靠 250ms 看门狗，光标能越过主屏边界（用户看到鼠标露到副屏）。
        // 硬约束轮询必须在一帧（~16ms）级别。
        Assert.True(
            TakeoverController.ContainmentInterval <= TimeSpan.FromMilliseconds(32),
            $"光标硬约束间隔 {TakeoverController.ContainmentInterval} 偏长");
    }

    [Fact]
    public async Task ContainCursor_PullsEscapedCursorBackIntoPrimaryScreen()
    {
        var clipper = new FakeClipper();
        var engine = Create(clipper, new(), new());

        await engine.EnterTakeoverAsync(new TakeoverContext(Primary, Secondary));

        // 裁剪被清掉（Windows 焦点切换）且光标已经跑到副屏上。
        clipper.Current = null;
        clipper.CursorX = 3000;
        clipper.CursorY = 900;

        engine.ContainCursor();

        // 裁剪补回来了，光标被拉回主屏边界内。
        Assert.Equal(Primary, clipper.Current);
        Assert.NotNull(clipper.LastMove);
        Assert.InRange(clipper.CursorX, Primary.X, Primary.Right - 1);
        Assert.InRange(clipper.CursorY, Primary.Y, Primary.Bottom - 1);
    }

    [Fact]
    public async Task ContainCursor_LeavesCursorInsidePrimaryScreenAlone()
    {
        var clipper = new FakeClipper();
        var engine = Create(clipper, new(), new());

        await engine.EnterTakeoverAsync(new TakeoverContext(Primary, Secondary));
        clipper.CursorX = 1200;
        clipper.CursorY = 800;

        engine.ContainCursor();

        Assert.Null(clipper.LastMove);
    }

    [Fact]
    public async Task ContainCursor_DoesNothingWhileGestureUnlocked()
    {
        var clipper = new FakeClipper();
        var engine = Create(clipper, new(), new());

        await engine.EnterTakeoverAsync(new TakeoverContext(Primary, Secondary));
        engine.SetCursorClipSuspended(true);

        clipper.CursorX = 3000;
        clipper.CursorY = 900;
        engine.ContainCursor();

        // 解锁期间光标可以自由去副屏：不拉回、不重裁。
        Assert.Null(clipper.LastMove);
        Assert.Null(clipper.Current);
    }

    [Fact]
    public async Task UnlockedGesture_ResumeDoesNotReportFalseTamper()
    {
        // 挂起裁剪是我们主动解除的，恢复时不该报成「被外部程序篡改」，
        // 否则每次用过界手势都会弹一次假告警。
        var clipper = new FakeClipper();
        var reports = new List<string>();
        var engine = Create(clipper, reports, new());

        await engine.EnterTakeoverAsync(new TakeoverContext(Primary, Secondary));

        engine.SetCursorClipSuspended(true);
        engine.SetCursorClipSuspended(false);

        Assert.Equal(Primary, clipper.Current);
        Assert.Empty(reports);
    }
}
