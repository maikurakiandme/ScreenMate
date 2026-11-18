namespace ScreenMate.Core.Takeover;

/// <summary>
/// 过界手势监视器：轮询修饰键的按下/抬起边沿。
/// 用轮询而非低级键盘钩子：不注入、不改全局状态，按键状态本来就是全局的；
/// 代价是约 30ms 的响应延迟，对「解锁光标」这种动作完全够用。
///
/// 安全阀：**鼠标还按着的时候不裁回**。
/// 「按住 Alt 解锁、松开裁回」这个模型有个固有风险：用户按住 Alt 在副屏上点击，
/// 一旦中途松开 Alt，光标立刻被裁回主屏，那一下点击就落到主屏的窗口上了
/// （真机实测，见 docs/research/05-real-screen-regression.md 的 interact 阶段）。
/// 因此修饰键抬起时先看看鼠标状态：按着就等松开鼠标再裁回。
/// </summary>
public sealed class InputModeWatcher : IDisposable
{
    private readonly Func<bool> _isModifierDown;
    private readonly Func<bool>? _isPointerDown;
    private readonly System.Threading.Timer _timer;
    private readonly object _gate = new();
    private bool _wasDown;
    private bool _lockPending;

    public InputModeWatcher(
        Func<bool> isModifierDown,
        TimeSpan? interval = null,
        Func<bool>? isPointerDown = null)
    {
        _isModifierDown = isModifierDown;
        _isPointerDown = isPointerDown;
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
            _wasDown = SafeCheck(_isModifierDown);
            _lockPending = false;
        }
    }

    public void Dispose() => _timer.Dispose();

    private void Tick()
    {
        Action? action = null;

        lock (_gate)
        {
            var down = SafeCheck(_isModifierDown);

            if (down)
            {
                _lockPending = false;
                if (!_wasDown)
                {
                    _wasDown = true;
                    action = UnlockRequested;
                }
            }
            else if (_wasDown)
            {
                _wasDown = false;

                // 鼠标还按着：先不裁回，等松开鼠标再锁（否则用户的点击会落到主屏）。
                if (SafeCheck(_isPointerDown))
                {
                    _lockPending = true;
                }
                else
                {
                    action = LockRequested;
                }
            }
            else if (_lockPending)
            {
                // 之前推迟的裁回：鼠标已松开，现在补上。
                if (SafeCheck(_isPointerDown))
                {
                    return;
                }

                _lockPending = false;
                action = LockRequested;
            }
        }

        action?.Invoke();
    }

    private bool SafeCheck(Func<bool>? check)
    {
        if (check is null)
        {
            return false;
        }

        try
        {
            return check();
        }
        catch (Exception)
        {
            return false;
        }
    }
}
