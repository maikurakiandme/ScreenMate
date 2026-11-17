using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Tests;

public class InputModeWatcherTests
{
    private sealed class KeyState
    {
        public bool Down { get; set; }

        public readonly ManualResetEventSlim Unlocked = new(false);

        public readonly ManualResetEventSlim Locked = new(false);
    }

    private static InputModeWatcher Create(KeyState state)
    {
        var watcher = new InputModeWatcher(() => state.Down, TimeSpan.FromMilliseconds(10));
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
}
