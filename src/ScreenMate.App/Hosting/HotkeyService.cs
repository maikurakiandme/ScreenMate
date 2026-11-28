using System.Runtime.InteropServices;
using System.Windows.Interop;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Hosting;

/// <summary>
/// 全局热键注册（默认 Ctrl+Alt+M 紧急恢复）。
/// 用隐藏的 HwndSource 接收 WM_HOTKEY。
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int GWL_EXSTYLE = -20;

    /// <summary>WS_EX_TOOLWINDOW：工具窗口不进任务栏、也不进 Alt+Tab。</summary>
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    private readonly HwndSource _source;
    private readonly Action _onTriggered;
    private readonly Action<string>? _log;
    private int _registeredId;

    public HotkeyService(HotkeyGesture gesture, Action onTriggered, Action<string>? log = null)
    {
        _onTriggered = onTriggered;
        _log = log;

        var parameters = new HwndSourceParameters("ScreenMateHotkey")
        {
            Width = 0,
            Height = 0,
            PositionX = -32000,
            PositionY = -32000,
        };

        _source = new HwndSource(parameters);
        _source.AddHook(WindowProc);

        // 这个窗口只是用来收 WM_HOTKEY 的后台消息窗口，但它默认是个普通顶层窗口，
        // 会在任务栏上留一个空白窗口条目（用户反馈）。改成工具窗口就没了。
        SetWindowLongPtr(
            _source.Handle,
            GWL_EXSTYLE,
            new IntPtr(GetWindowLongPtr(_source.Handle, GWL_EXSTYLE).ToInt64() | WS_EX_TOOLWINDOW));

        if (!TryRegister(gesture))
        {
            throw new InvalidOperationException($"热键 {gesture.VirtualKey} 注册失败（可能已被其他程序占用）。");
        }
    }

    public void Dispose()
    {
        if (_registeredId != 0)
        {
            UnregisterHotKey(_source.Handle, _registeredId);
            _registeredId = 0;
        }

        _source.RemoveHook(WindowProc);
        _source.Dispose();
    }

    private bool TryRegister(HotkeyGesture gesture)
    {
        _registeredId = 0xA1;

        // MOD_NOREPEAT：按住不放不重复触发（否则系统按键重复会连续弹好几个恢复动作）。
        return RegisterHotKey(
            _source.Handle,
            _registeredId,
            gesture.Modifiers | HotkeyGesture.ModNoRepeat,
            gesture.VirtualKey);
    }

    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            _log?.Invoke($"收到 WM_HOTKEY id={wParam.ToInt32()}（期望 {_registeredId}）。");
            if (wParam.ToInt32() == _registeredId)
            {
                _onTriggered();
            }
        }

        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
