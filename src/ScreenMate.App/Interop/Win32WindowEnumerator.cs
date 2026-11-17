using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Interop;

/// <summary>顶层窗口枚举（EnumWindows）。</summary>
public sealed class Win32WindowEnumerator : IWindowEnumerator
{
    public IReadOnlyList<WindowInfo> EnumerateTopLevelWindows()
    {
        var windows = new List<WindowInfo>();

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            NativeMethods.GetWindowRect(hWnd, out var rect);

            windows.Add(new WindowInfo(
                hWnd,
                (int)pid,
                new ScreenRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top),
                NativeMethods.IsWindowVisible(hWnd),
                NativeMethods.IsIconic(hWnd),
                NativeMethods.GetWindowTextLength(hWnd) > 0));

            return true;
        }, IntPtr.Zero);

        return windows;
    }
}
