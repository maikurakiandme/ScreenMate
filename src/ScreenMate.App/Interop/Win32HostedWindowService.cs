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
    private readonly Dictionary<nint, ScreenRect> _rects = new();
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
        // 跨 DPI 搬运必须分两步（见 docs/design/10-takeover-robustness.md）：
        // 一次调用同时改位置与尺寸时，尺寸会按窗口「原来所在屏」的 DPI 解释，
        // 跨到异缩放屏后就被缩放（实测 200% 主屏 → 100% 副屏：1280x1080 变成 640x540）。
        // 先只移动（窗口跨屏、系统切换它的 DPI 上下文），再按目标屏的像素设尺寸。
        NativeMethods.SetWindowPos(
            handle,
            IntPtr.Zero,
            target.X,
            target.Y,
            0,
            0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);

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

        // 额外记下当前的物理矩形：SetWindowPlacement 的尺寸会被按 96dpi 虚拟化放大
        // （实测 2160x1242 → 4320x1830），还原时要用两段式移动把尺寸精确放回去。
        if (NativeMethods.GetWindowRect(handle, out var rect))
        {
            _rects[handle] = new ScreenRect(
                rect.Left,
                rect.Top,
                rect.Right - rect.Left,
                rect.Bottom - rect.Top);
        }

        // 记下它原本是不是 topmost 窗口：托管时会被提到 topmost 层，还原时必须退回去，
        // 否则那个窗口会永久压在其他窗口上面。
        var exStyle = NativeMethods.GetWindowLongPtr(handle, NativeMethods.GWL_EXSTYLE);
        _wasTopMost[handle] = (exStyle.ToInt64() & NativeMethods.WS_EX_TOPMOST) != 0;
    }

    public void RestorePlacement(nint handle)
    {
        var wasMaximized = false;
        if (_placements.TryGetValue(handle, out var placement))
        {
            placement.length = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>();
            NativeMethods.SetWindowPlacement(handle, ref placement);
            wasMaximized = placement.showCmd == NativeMethods.SW_SHOWMAXIMIZED;
            _placements.Remove(handle);
        }

        // 位置与尺寸用两段式移动还原（SetWindowPlacement 里的尺寸会被 DPI 虚拟化放大）。
        // 最大化状态不插手：最大化时窗口由系统决定大小。
        if (!wasMaximized && _rects.TryGetValue(handle, out var rect))
        {
            Move(handle, rect);
        }

        _rects.Remove(handle);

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
