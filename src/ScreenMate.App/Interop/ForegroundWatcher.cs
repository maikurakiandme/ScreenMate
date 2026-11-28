using System.Runtime.InteropServices;

namespace ScreenMate.App.Interop;

/// <summary>
/// 前台窗口变化监听（SetWinEventHook / EVENT_SYSTEM_FOREGROUND）。
///
/// 为什么必须有它：Windows 在**切换前台窗口**时会清掉光标裁剪矩形
/// （这是窗口获得焦点时的默认行为，见 docs/design/10-takeover-robustness.md）。
/// 只靠 250ms 的看门狗补裁剪，焦点切换后有近 0.25s 光标不受约束 —— 实测这段时间里
/// 光标会越过主屏边界跑到副屏上（用户看到的「鼠标露到第二屏一点」）。
/// 事件钩子能在焦点切换后 1ms 内补上裁剪，把这个窗口压到几乎为零。
///
/// 约束：钩子回调在**调用 SetWinEventHook 的线程**上触发（该线程需要有消息循环），
/// 所以必须在 UI 线程创建；回调里只做 Win32 调用，不碰 WPF 对象。
/// </summary>
public sealed class ForegroundWatcher : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    private readonly Action _onChanged;

    /// <summary>委托必须保持引用，否则会被 GC 回收，钩子回调会变成野指针。</summary>
    private WinEventProc? _callback;

    private nint _hook;

    public ForegroundWatcher(Action onChanged)
    {
        _onChanged = onChanged;
    }

    /// <summary>安装钩子（必须在有消息循环的线程上调用，例如 UI 线程）。</summary>
    public void Start()
    {
        if (_hook != nint.Zero)
        {
            return;
        }

        _callback = OnForegroundChanged;
        _hook = SetWinEventHook(
            EVENT_SYSTEM_FOREGROUND,
            EVENT_SYSTEM_FOREGROUND,
            nint.Zero,
            _callback,
            0,
            0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    }

    public void Dispose()
    {
        if (_hook != nint.Zero)
        {
            UnhookWinEvent(_hook);
            _hook = nint.Zero;
        }

        _callback = null;
    }

    private void OnForegroundChanged(
        nint hWinEvent,
        uint eventType,
        nint hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        try
        {
            _onChanged();
        }
        catch (Exception)
        {
            // 钩子回调里抛异常会拖垮整个消息循环，静默忽略即可（调用方自己会记日志）。
        }
    }

    private delegate void WinEventProc(
        nint hWinEvent,
        uint eventType,
        nint hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(
        uint eventMin,
        uint eventMax,
        nint hmodWinEventProc,
        WinEventProc lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(nint hWinEventHook);
}
