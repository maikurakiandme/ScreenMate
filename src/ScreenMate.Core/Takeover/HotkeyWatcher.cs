namespace ScreenMate.Core.Takeover;

/// <summary>
/// 全局快捷键轮询器：按边沿检测组合键（修饰键 + 主键）是否被按下。
/// 与 <see cref="IDisplayEngine"/> 无关，纯逻辑，便于单测。
/// 用于「紧急恢复」这类安全兜底：即使系统热键被别的程序抢走，也能靠按键状态兜住。
/// </summary>
public sealed class HotkeyWatcher : IDisposable
{
    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;
    private const int VK_LWIN = 0x5B;

    private readonly HotkeyGesture _gesture;
    private readonly Func<int, bool> _isKeyDown;
    private readonly System.Threading.Timer? _timer;
    private readonly object _gate = new();
    private bool _wasDown;

    public HotkeyWatcher(HotkeyGesture gesture, Func<int, bool> isKeyDown, TimeSpan? interval = null)
    {
        _gesture = gesture;
        _isKeyDown = isKeyDown;
        _timer = new System.Threading.Timer(_ => Poll(), null, interval ?? TimeSpan.FromMilliseconds(30), interval ?? TimeSpan.FromMilliseconds(30));
    }

    /// <summary>组合键被按下一次（边沿触发）。</summary>
    public event Action? Triggered;

    /// <summary>立即检查一次（供测试与手动驱动）。</summary>
    public void Poll()
    {
        bool down;
        lock (_gate)
        {
            down = IsDown();
            if (down == _wasDown)
            {
                return;
            }

            _wasDown = down;
        }

        if (down)
        {
            Triggered?.Invoke();
        }
    }

    public void Dispose() => _timer?.Dispose();

    private bool IsDown()
    {
        try
        {
            if ((_gesture.Modifiers & HotkeyGesture.ModAlt) != 0 && !_isKeyDown(VK_MENU))
            {
                return false;
            }

            if ((_gesture.Modifiers & HotkeyGesture.ModControl) != 0 && !_isKeyDown(VK_CONTROL))
            {
                return false;
            }

            if ((_gesture.Modifiers & HotkeyGesture.ModShift) != 0 && !_isKeyDown(VK_SHIFT))
            {
                return false;
            }

            if ((_gesture.Modifiers & HotkeyGesture.ModWin) != 0 && !_isKeyDown(VK_LWIN))
            {
                return false;
            }

            return _isKeyDown((int)_gesture.VirtualKey);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
