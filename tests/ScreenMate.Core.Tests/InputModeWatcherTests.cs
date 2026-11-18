using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Tests;

public class InputModeWatcherTests
{
    private sealed class KeyState
    {
        public bool Down { get; set; }

        public bool PointerDown { get; set; }

        public readonly ManualResetEventSlim Unlocked = new(false);

        public readonly ManualResetEventSlim Locked = new(false);
    }

    private static InputModeWatcher Create(KeyState state)
    {
        var watcher = new InputModeWatcher(
            () => state.Down,
            TimeSpan.FromMilliseconds(10),
            () => state.PointerDown);
        watcher.UnlockRequested += () => state.Unlocked.Set();
        watcher.LockRequested += () => state.Locked.Set();
        return watcher;
    }

    [Fact]
    public void PressAndRelease_TriggersUnlockThenLock()
    {
        var state = new KeyState();
        using var watcher = Create(state);

        state.Down = true;
        Assert.True(state.Unlocked.Wait(TimeSpan.FromSeconds(2)), "应触发解锁。");

        state.Down = false;
        Assert.True(state.Locked.Wait(TimeSpan.FromSeconds(2)), "应触发锁定。");
    }

    [Fact]
    public void Resync_WhileKeyHeld_DoesNotUnlock()
    {
        var state = new KeyState { Down = true };
        using var watcher = Create(state);

        // 接管状态变化时重新对齐：此时 Alt 已经按住，不应立刻解锁。
        watcher.Resync();

        Assert.False(state.Unlocked.Wait(TimeSpan.FromMilliseconds(300)), "重新对齐后不应触发解锁。");
    }

    [Fact]
    public void NoPress_NoEvents()
    {
        var state = new KeyState();
        using var watcher = Create(state);

        Assert.False(state.Unlocked.Wait(TimeSpan.FromMilliseconds(300)));
        Assert.False(state.Locked.Wait(TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public void ReleaseModifierWhilePointerDown_DoesNotLockUntilPointerReleased()
    {
        // 副屏上按住 Alt 点击时松开 Alt：光标不能立刻裁回，否则那一下点击会落到主屏。
        var state = new KeyState();
        using var watcher = Create(state);

        state.Down = true;
        Assert.True(state.Unlocked.Wait(TimeSpan.FromSeconds(2)), "应触发解锁。");

        state.PointerDown = true;
        state.Down = false;

        Assert.False(state.Locked.Wait(TimeSpan.FromMilliseconds(400)), "鼠标还按着时不应裁回。");

        state.PointerDown = false;
        Assert.True(state.Locked.Wait(TimeSpan.FromSeconds(2)), "鼠标松开后应补上裁回。");
    }

    [Fact]
    public void ReleaseModifierWithPointerUp_LocksImmediately()
    {
        var state = new KeyState();
        using var watcher = Create(state);

        state.Down = true;
        Assert.True(state.Unlocked.Wait(TimeSpan.FromSeconds(2)), "应触发解锁。");

        state.Down = false;
        Assert.True(state.Locked.Wait(TimeSpan.FromSeconds(2)), "鼠标没按着时应立即裁回。");
    }
}
