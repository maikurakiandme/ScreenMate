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

            // WS_EX_TOOLWINDOW 必须在创建时就带上：HwndSource 的默认 WindowStyle 含 WS_VISIBLE，
            // 「先建成普通顶层窗口、事后再补样式」会让任务栏按钮闪一下（开机自启时最明显）。
            ExtendedWindowStyle = WS_EX_TOOLWINDOW,
        };

        _source = new HwndSource(parameters);
        _source.AddHook(WindowProc);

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

}
