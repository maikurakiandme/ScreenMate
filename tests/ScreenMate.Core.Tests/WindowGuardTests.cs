using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Tests;

public class WindowGuardTests
{
    private static readonly ScreenRect Primary = new(0, 0, 1920, 1080);
    private static readonly ScreenRect Secondary = new(1920, 0, 2560, 1440);

    private sealed class FakeEnumerator(params WindowInfo[] windows) : IWindowEnumerator
    {
        public IReadOnlyList<WindowInfo> EnumerateTopLevelWindows() => windows;
    }

    private sealed class RecordingMover : IWindowMover
    {
        public List<(nint Handle, ScreenRect Target)> Moves { get; } = new();

        public void Move(nint handle, ScreenRect target) => Moves.Add((handle, target));
    }

    private static WindowInfo Window(
        nint handle = 1,
        int pid = 100,
        ScreenRect? rect = null,
        bool visible = true,
        bool minimized = false,
        bool hasTitle = true)
        => new(handle, pid, rect ?? new ScreenRect(2000, 100, 800, 600), visible, minimized, hasTitle);

    [Fact]
    public void WindowOnSecondary_IsMovedBackToPrimary()
    {
        var mover = new RecordingMover();
        var guard = new WindowGuard(
            FakeTopology.WithSecondary(Secondary),
            new FakeEnumerator(Window(pid: 100)),
            mover,
            ownProcessId: 999);

        var moved = guard.Sweep();

        Assert.Equal(1, moved);
        var move = Assert.Single(mover.Moves);
        Assert.True(Primary.Contains(move.Target), $"搬移目标 {move.Target} 应落在主屏 {Primary} 内。");
    }

    [Fact]
    public void WindowAlreadyOnPrimary_IsNotMoved()
    {
        var mover = new RecordingMover();
        var guard = new WindowGuard(
            FakeTopology.WithSecondary(Secondary),
            new FakeEnumerator(Window(rect: new ScreenRect(100, 100, 800, 600))),
            mover,
            ownProcessId: 100);

        Assert.Equal(0, guard.Sweep());
        Assert.Empty(mover.Moves);
    }

    [Fact]
    public void WindowBarelyOverlappingSecondary_IsNotMoved()
    {
        // 宽度超过主屏、只探出副屏几像素的窗口（真实机器上很常见）：
        // 不能当越界窗口搬，否则用户的窗口会被反复拽动。
        var mover = new RecordingMover();
        var guard = new WindowGuard(
            FakeTopology.WithSecondary(Secondary),
            new FakeEnumerator(Window(rect: new ScreenRect(0, 0, 1940, 800))),
            mover,
            ownProcessId: 999);

        Assert.Equal(0, guard.Sweep());
        Assert.Empty(mover.Moves);
    }

    [Fact]
    public void WindowMostlyOnSecondary_IsMovedBack()
    {
        // 超过一半面积在副屏上 → 算“搬过去了”，要被搬回。
        var mover = new RecordingMover();
        var guard = new WindowGuard(
            FakeTopology.WithSecondary(Secondary),
            new FakeEnumerator(Window(rect: new ScreenRect(1800, 100, 800, 600))),
            mover,
            ownProcessId: 999);

        Assert.Equal(1, guard.Sweep());
        Assert.Single(mover.Moves);
    }

    [Fact]
    public void IsMostlyOn_UsesOverlapAreaRatio()
    {
        var secondary = new ScreenRect(1920, 0, 2560, 1440);

        // 完全在副屏上
        Assert.True(new ScreenRect(2000, 100, 800, 600).IsMostlyOn(secondary));
        // 只探出 20px（2.5%）
        Assert.False(new ScreenRect(0, 0, 1940, 800).IsMostlyOn(secondary));
        // 一半跨过去（边界情况：刚好一半不算）
        Assert.False(new ScreenRect(1520, 100, 800, 600).IsMostlyOn(secondary));
        // 明显过半
        Assert.True(new ScreenRect(1700, 100, 800, 600).IsMostlyOn(secondary));
    }

    [Theory]
    [InlineData(false, false, true)]   // 不可见
    [InlineData(true, true, true)]     // 最小化
    [InlineData(true, false, false)]  // 无标题（工具窗口等）
    public void IneligibleWindows_AreNotMoved(bool visible, bool minimized, bool hasTitle)
    {
        var mover = new RecordingMover();
        var guard = new WindowGuard(
            FakeTopology.WithSecondary(Secondary),
            new FakeEnumerator(Window(visible: visible, minimized: minimized, hasTitle: hasTitle)),
            mover,
            ownProcessId: 100);

        Assert.Equal(0, guard.Sweep());
    }

    [Fact]
    public void OwnProcessWindow_IsNotMoved()
    {
        var mover = new RecordingMover();
        var guard = new WindowGuard(
            FakeTopology.WithSecondary(Secondary),
            new FakeEnumerator(Window(pid: 42)),
            mover,
            ownProcessId: 42);

        Assert.Equal(0, guard.Sweep());
        Assert.Empty(mover.Moves);
    }

    [Fact]
    public void ExemptWindow_IsNotMoved()
    {
        var mover = new RecordingMover();
        var guard = new WindowGuard(
            FakeTopology.WithSecondary(Secondary),
            new FakeEnumerator(Window(handle: 42)),
            mover,
            ownProcessId: 999,
            exempt: handle => handle == 42);

        Assert.Equal(0, guard.Sweep());
        Assert.Empty(mover.Moves);
    }

    [Fact]
    public void ComputeTarget_KeepsOffsetInsidePrimary()
    {
        // 窗口在副屏内偏移 300px，搬回主屏后应保持 300 的横向偏移。
        var target = WindowGuard.ComputeTarget(new ScreenRect(2220, 200, 800, 600), Primary, Secondary);

        Assert.Equal(Primary.X + 300, target.X);
        Assert.Equal(200, target.Y);
        Assert.Equal(800, target.Width);
    }

    [Fact]
    public void ComputeTarget_ClampsOffsetThatExceedsPrimaryWidth()
    {
        var target = WindowGuard.ComputeTarget(new ScreenRect(4400, 200, 800, 600), Primary, Secondary);

        Assert.True(target.X >= Primary.X);
        Assert.True(target.Right <= Primary.Right, $"目标 {target} 超出主屏 {Primary}。");
    }

    [Fact]
    public void ComputeTarget_WiderThanPrimary_ShrinksToPrimaryWidth()
    {
        var target = WindowGuard.ComputeTarget(new ScreenRect(2000, 0, 3000, 900), Primary, Secondary);

        Assert.Equal(Primary.Width, target.Width);
    }
}
