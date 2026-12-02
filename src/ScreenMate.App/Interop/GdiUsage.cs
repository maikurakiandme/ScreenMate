using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ScreenMate.App.Interop;

/// <summary>
/// 进程的 GDI / USER 对象计数（GetGuiResources）。
///
/// <para><b>为什么需要</b>：Windows 给每个进程的 GDI 对象数有上限（默认 10000，
/// 见 <c>HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows\GDIProcessHandleQuota</c>）。
/// 打满之后，<b>所有依赖 GDI 的绘制全部失败</b>：
/// 托盘右键菜单画不出来（ToolStrip.OnPaint 抛 ExternalException）、
/// WPF 窗口变白板（HwndTarget 的 GetDC 失败 → 渲染目标死掉）→ 最后进程崩掉。
/// 这类故障在日志里几乎不留痕迹（只有几行 GDI 异常），所以要有主动监控。</para>
/// </summary>
internal static class GdiUsage
{
    /// <summary>GR_GDIOBJECTS：GDI 对象数。</summary>
    private const uint GR_GDIOBJECTS = 0;

    /// <summary>GR_USEROBJECTS：USER 对象数（窗口、菜单等）。</summary>
    private const uint GR_USEROBJECTS = 1;

    /// <summary>系统默认的 GDI 对象上限（每个进程）。</summary>
    public const uint DefaultQuota = 10000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);

    /// <summary>当前进程的 GDI 对象数。</summary>
    public static uint GdiObjects() => Count(GR_GDIOBJECTS);

    /// <summary>当前进程的 USER 对象数。</summary>
    public static uint UserObjects() => Count(GR_USEROBJECTS);

    private static uint Count(uint flags)
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return GetGuiResources(process.Handle, flags);
        }
        catch (Exception)
        {
            return 0;
        }
    }
}
