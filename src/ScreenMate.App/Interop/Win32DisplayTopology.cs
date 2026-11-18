using System.Runtime.InteropServices;
using ScreenMate.Core.Display;

namespace ScreenMate.App.Interop;

/// <summary>
/// 显示器拓扑的 Win32 实现：EnumDisplayMonitors + GetMonitorInfo，返回物理像素坐标
/// （不受进程 DPI 虚拟化影响，是容器定位与裁剪的权威来源）。
/// </summary>
public sealed class Win32DisplayTopology : IDisplayTopology
{
    private const uint MONITORINFOF_PRIMARY = 0x00000001;

    public ScreenRect Primary { get; private set; }

    public IReadOnlyList<ScreenRect> SecondaryScreens { get; private set; } = Array.Empty<ScreenRect>();

    public bool HasSecondary => SecondaryScreens.Count > 0;

    /// <summary>拓扑变化事件（热插拔后由 <see cref="Refresh" /> 触发）。</summary>
    public event EventHandler? Changed;

    public Win32DisplayTopology()
    {
        Refresh();
    }

    /// <summary>重新枚举显示器（热插拔后调用）。</summary>
    public void Refresh()
    {
        var monitors = new List<(ScreenRect Rect, bool IsPrimary)>();

        NativeMethods.EnumDisplayMonitors(
            IntPtr.Zero,
            IntPtr.Zero,
            (hMonitor, _, _, _) =>
            {
                var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
                if (NativeMethods.GetMonitorInfo(hMonitor, ref info))
                {
                    var r = info.rcMonitor;
                    monitors.Add((
                        new ScreenRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top),
                        (info.dwFlags & MONITORINFOF_PRIMARY) != 0));
                }

                return true;
            },
            IntPtr.Zero);

        var primary = monitors.FirstOrDefault(m => m.IsPrimary);
        if (primary.Rect.IsEmpty)
        {
            primary = monitors.Count > 0 ? monitors[0] : default;
        }

        Primary = primary.Rect;
        SecondaryScreens = monitors
            .Where(m => !m.IsPrimary && !m.Rect.IsEmpty)
            .Select(m => m.Rect)
            .ToList();

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
