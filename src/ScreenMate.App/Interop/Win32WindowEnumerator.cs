using System.Text;
using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Interop;

/// <summary>
/// 顶层窗口枚举（Win32 EnumWindows）。
///
/// 过滤掉系统外壳窗口（桌面、任务栏等）：它们天然铺满整块虚拟桌面，
/// 若不排除，窗口守卫会把「桌面窗口」当成越界窗口每 500ms 搬一次（纯浪费，还会刷日志）。
/// </summary>
public sealed class Win32WindowEnumerator : IWindowEnumerator
{
    /// <summary>系统外壳窗口的类名：桌面、壁纸宿主、任务栏、输入法浮窗等，都不该被守卫搬。</summary>
    private static readonly string[] ShellClasses =
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow",
        "Windows.UI.Core.CoreWindow",
        "IME",
        "MSCTFIME UI",
        "GDI+ Hook Window Class",
        "GDI+ Window",
    };

    public IReadOnlyList<WindowInfo> EnumerateTopLevelWindows()
    {
        var windows = new List<WindowInfo>();

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            NativeMethods.GetWindowRect(hWnd, out var rect);

            var title = new StringBuilder(512);
            NativeMethods.GetWindowText(hWnd, title, title.Capacity);

            var className = new StringBuilder(256);
            NativeMethods.GetClassName(hWnd, className, className.Capacity);

            if (!IsShellWindow(className.ToString()))
            {
                windows.Add(new WindowInfo(
                    hWnd,
                    (int)pid,
                    new ScreenRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top),
                    NativeMethods.IsWindowVisible(hWnd),
                    NativeMethods.IsIconic(hWnd),
                    NativeMethods.GetWindowTextLength(hWnd) > 0));
            }

            return true;
        }, IntPtr.Zero);

        return windows;
    }

    private static bool IsShellWindow(string className)
    {
        foreach (var shell in ShellClasses)
        {
            if (string.Equals(className, shell, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
