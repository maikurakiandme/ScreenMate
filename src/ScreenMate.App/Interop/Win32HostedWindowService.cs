using System.Diagnostics;
using System.Text;
using ScreenMate.Content.Hosting;
using ScreenMate.Core.Display;

namespace ScreenMate.App.Interop;

/// <summary>
/// 宿主窗口服务的 Win32 实现：枚举窗口（含进程名/标题）、移动、置顶、记录与还原窗口放置。
/// 窗口放置信息用 WINDOWPLACEMENT 记录（含最大化/最小化状态），还原时原样恢复。
/// </summary>
public sealed class Win32HostedWindowService : IHostedWindowService
{
    private readonly Dictionary<nint, NativeMethods.WINDOWPLACEMENT> _placements = new();
    private readonly Dictionary<nint, bool> _wasTopMost = new();

    public IReadOnlyList<HostedWindowCandidate> Enumerate()
    {
        var windows = new List<HostedWindowCandidate>();

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            NativeMethods.GetWindowRect(hWnd, out var rect);

            var title = new StringBuilder(512);
            NativeMethods.GetWindowText(hWnd, title, title.Capacity);

            windows.Add(new HostedWindowCandidate(
                hWnd,
                ProcessNameOf((int)pid),
                title.ToString(),
                new ScreenRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top),
                NativeMethods.IsWindowVisible(hWnd),
                NativeMethods.IsIconic(hWnd)));

            return true;
        }, IntPtr.Zero);

        return windows;
    }

    public HostedWindowCandidate? GetForeground()
    {
        var handle = NativeMethods.GetForegroundWindow();
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        return Enumerate().FirstOrDefault(w => w.Handle == handle) is { } found && found.Handle != 0
            ? found
            : null;
    }

    public void Move(nint handle, ScreenRect target)
    {
        NativeMethods.SetWindowPos(
            handle,
            IntPtr.Zero,
            target.X,
            target.Y,
            target.Width,
            target.Height,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
    }

    public void BringToTop(nint handle)
    {
        NativeMethods.SetWindowPos(
            handle,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    public void RememberPlacement(nint handle)
    {
        var placement = new NativeMethods.WINDOWPLACEMENT
        {
            length = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>(),
        };

        if (NativeMethods.GetWindowPlacement(handle, ref placement))
        {
            _placements[handle] = placement;
        }

        // 记下它原本是不是 topmost 窗口：托管时会被提到 topmost 层，还原时必须退回去，
        // 否则那个窗口会永久压在其他窗口上面。
        var exStyle = NativeMethods.GetWindowLongPtr(handle, NativeMethods.GWL_EXSTYLE);
        _wasTopMost[handle] = (exStyle.ToInt64() & NativeMethods.WS_EX_TOPMOST) != 0;
    }

    public void RestorePlacement(nint handle)
    {
        if (_placements.TryGetValue(handle, out var placement))
        {
            placement.length = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>();
            NativeMethods.SetWindowPlacement(handle, ref placement);
            _placements.Remove(handle);
        }

        // 原本不是 topmost 的，退回普通层（SWP_NOACTIVATE 避免抢焦点）。
        if (_wasTopMost.TryGetValue(handle, out var wasTopMost) && !wasTopMost)
        {
            NativeMethods.SetWindowPos(
                handle,
                NativeMethods.HWND_NOTOPMOST,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }

        _wasTopMost.Remove(handle);
    }

    /// <summary>进程名（不含 .exe）；取不到时返回空串。</summary>
    private static string ProcessNameOf(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch (Exception)
        {
            // 进程可能已退出或无权限访问。
            return string.Empty;
        }
    }
}
