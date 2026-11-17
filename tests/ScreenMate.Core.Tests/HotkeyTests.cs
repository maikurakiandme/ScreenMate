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
        var down = new HashSet<int>();
        using var watcher = new HotkeyWatcher(
            HotkeyGesture.Parse("Ctrl+Alt+M")!,
            vk => down.Contains(vk),
            TimeSpan.FromMilliseconds(10));

        var triggered = 0;
        watcher.Triggered += () => triggered++;

        down.Add(VK_CONTROL);
        down.Add(VK_MENU);
        down.Add((int)'M');
        Thread.Sleep(80);
        Assert.Equal(1, triggered);

        // 保持按住不应重复触发
        Thread.Sleep(80);
        Assert.Equal(1, triggered);

        down.Clear();
        Thread.Sleep(80);
        Assert.Equal(1, triggered);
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
