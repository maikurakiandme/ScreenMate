using System.Diagnostics;
using System.Text;
using ScreenMate.Content.Hosting;
using ScreenMate.Core.Display;

namespace ScreenMate.App.Interop;

/// <summary>
/// 托管窗口服务的 Win32 实现（2026-12-12 重做后只做两件事：枚举、搬运）。
///
/// <para><b>没有置顶、没有记录/还原</b>：新版托管模式不与任何窗口抢 z 序
/// （旧版 RaiseTop 抢 z 序是「托管失效 + 托盘无响应」的根源，docs 见
/// <c>HostedAppPlanner</c> 类注释）。取消托管 = 把窗口挪回主屏，位置交给
/// <c>HostedAppPlanner.ComputeTarget</c> 计算。</para>
/// </summary>
public sealed class Win32HostedWindowService : IHostedWindowService
{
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

    public void Move(nint handle, ScreenRect target)
    {
        // 最大化的窗口「大小」由所在屏决定：只挪位置（系统会把它铺满新屏）。
        if (NativeMethods.IsZoomed(handle))
        {
            NativeMethods.SetWindowPos(
                handle,
                IntPtr.Zero,
                target.X,
                target.Y,
                0,
                0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
            return;
        }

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
