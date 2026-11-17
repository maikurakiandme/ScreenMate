using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace ScreenMate.App.Hosting;

/// <summary>
/// 全局热键注册（默认 Ctrl+Alt+M 紧急恢复）。
/// 用隐藏的 HwndSource 接收 WM_HOTKEY。
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;

    private readonly HwndSource _source;
    private readonly Action _onTriggered;
    private int _registeredId;

    public HotkeyService(string gesture, Action onTriggered)
    {
        _onTriggered = onTriggered;

        var parameters = new HwndSourceParameters("ScreenMateHotkey")
        {
            Width = 0,
            Height = 0,
            PositionX = -32000,
            PositionY = -32000,
        };

        _source = new HwndSource(parameters);
        _source.AddHook(WindowProc);

        if (!TryRegister(gesture))
        {
            throw new InvalidOperationException($"热键 {gesture} 注册失败（可能已被其他程序占用）。");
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

    private bool TryRegister(string gesture)
    {
        var parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        uint modifiers = 0;
        uint key = 0;

        foreach (var part in parts)
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control":
                    modifiers |= 0x0002;
                    break;
                case "alt":
                    modifiers |= 0x0001;
                    break;
                case "shift":
                    modifiers |= 0x0004;
                    break;
                case "win" or "windows":
                    modifiers |= 0x0008;
                    break;
                default:
                    if (Enum.TryParse<Key>(part, ignoreCase: true, out var parsedKey))
                    {
                        key = (uint)KeyInterop.VirtualKeyFromKey(parsedKey);
                    }

                    break;
            }
        }

        if (key == 0)
        {
            return false;
        }

        _registeredId = 0xA1;
        return RegisterHotKey(_source.Handle, _registeredId, modifiers, key);
    }

    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == _registeredId)
        {
            _onTriggered();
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
