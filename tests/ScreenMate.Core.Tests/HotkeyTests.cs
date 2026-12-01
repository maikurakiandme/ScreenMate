using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Tests;

public class HotkeyGestureTests
{
    [Fact]
    public void Parse_ReadsModifiersAndKey()
    {
        var gesture = HotkeyGesture.Parse("Ctrl+Alt+M");

        Assert.NotNull(gesture);
        Assert.Equal(HotkeyGesture.ModControl | HotkeyGesture.ModAlt, gesture!.Modifiers);
        Assert.Equal((uint)'M', gesture.VirtualKey);
    }

    [Fact]
    public void Parse_SupportsFunctionKeys()
    {
        var gesture = HotkeyGesture.Parse("Ctrl+F12");

        Assert.NotNull(gesture);
        Assert.Equal(0x70u + 11, gesture!.VirtualKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+NotAKey")]
    public void Parse_InvalidInput_ReturnsNull(string text)
    {
        Assert.Null(HotkeyGesture.Parse(text));
    }
}

public class HotkeyWatcherTests
{
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;

    [Fact]
    public void ComboPressed_TriggersOnce()
    {
        // 按键状态会被轮询线程读、被测试线程写 → 加锁（HashSet 并发读写不安全）。
        var gate = new object();
        var down = new HashSet<int>();
        bool IsDown(int vk)
        {
            lock (gate)
            {
                return down.Contains(vk);
            }
        }

        using var watcher = new HotkeyWatcher(
            HotkeyGesture.Parse("Ctrl+Alt+M")!,
            IsDown,
            TimeSpan.FromMilliseconds(10));

        var triggered = 0;
        var fired = new ManualResetEventSlim();
        watcher.Triggered += () =>
        {
            Interlocked.Increment(ref triggered);
            fired.Set();
        };

        lock (gate)
        {
            down.Add(VK_CONTROL);
            down.Add(VK_MENU);
            down.Add((int)'M');
        }

        // 等事件真的到达，而不是赌轮询定时器能在固定睡眠里跑起来
        // （CI 机器一忙，定时器回调就被排队 → 旧写法会假失败）。
        Assert.True(fired.Wait(TimeSpan.FromSeconds(5)), "按下组合键后 5 秒内没有触发");

        // 保持按住不应重复触发
        Thread.Sleep(120);
        Assert.Equal(1, Volatile.Read(ref triggered));

        lock (gate)
        {
            down.Clear();
        }

        Thread.Sleep(120);
        Assert.Equal(1, Volatile.Read(ref triggered));
    }

    [Fact]
    public void ModifierMissing_DoesNotTrigger()
    {
        var down = new HashSet<int> { (int)'M' };
        using var watcher = new HotkeyWatcher(
            HotkeyGesture.Parse("Ctrl+Alt+M")!,
            vk => down.Contains(vk),
            TimeSpan.FromMilliseconds(10));

        var triggered = 0;
        watcher.Triggered += () => triggered++;

        Thread.Sleep(100);
        Assert.Equal(0, triggered);
    }
}
