namespace ScreenMate.Core.Takeover;

/// <summary>
/// 过界手势监视器：轮询修饰键的按下/抬起边沿。
/// 用轮询而非低级键盘钩子：不注入、不改全局状态，按键状态本来就是全局的；
/// 代价是约 30ms 的响应延迟，对「解锁光标」这种动作完全够用。
/// </summary>
public sealed class InputModeWatcher : IDisposable
{
    private readonly Func<bool> _isModifierDown;
    private readonly System.Threading.Timer _timer;
    private readonly object _gate = new();
    private bool _wasDown;

    public InputModeWatcher(Func<bool> isModifierDown, TimeSpan? interval = null)
    {
        _isModifierDown = isModifierDown;
        _timer = new System.Threading.Timer(_ => Tick(), null, interval ?? TimeSpan.FromMilliseconds(30), interval ?? TimeSpan.FromMilliseconds(30));
    }

    /// <summary>修饰键按下（应解锁光标）。</summary>
    public event Action? UnlockRequested;

    /// <summary>修饰键抬起（应裁回主屏）。</summary>
    public event Action? LockRequested;

    /// <summary>重新对齐按键边沿（接管状态变化时调用，避免开机就误触发解锁）。</summary>
    public void Resync()
    {
        lock (_gate)
        {
            _wasDown = SafeCheck();
        }
    }

    public void Dispose() => _timer.Dispose();

    private void Tick()
    {
        bool down;
        lock (_gate)
        {
            down = SafeCheck();
            if (down == _wasDown)
            {
                return;
            }

            _wasDown = down;
        }

        if (down)
        {
            UnlockRequested?.Invoke();
        }
        else
        {
            LockRequested?.Invoke();
        }
    }

    private bool SafeCheck()
    {
        try
        {
            return _isModifierDown();
        }
        catch (Exception)
        {
            return false;
        }
    }
}
