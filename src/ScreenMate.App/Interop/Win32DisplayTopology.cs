using System.Runtime.InteropServices;
using ScreenMate.Core.Display;

namespace ScreenMate.App.Interop;

/// <summary>
/// 显示器拓扑的 Win32 实现：EnumDisplayMonitors + GetMonitorInfo，返回物理像素坐标
/// （不受进程 DPI 虚拟化影响，是容器定位与裁剪的权威来源）。
///
/// 每块屏带一个稳定 id（Win32 设备名 \\.\DISPLAY2）+ 友好描述（显示器型号），
/// 副屏选择器按 id 记忆用户的选择（见 docs/design/09-multi-display-and-hosted-app.md）。
/// </summary>
public sealed class Win32DisplayTopology : IDisplayTopology
{
    private const uint MONITORINFOF_PRIMARY = 0x00000001;

    public ScreenRect Primary { get; private set; }

    public IReadOnlyList<DisplayInfo> Screens { get; private set; } = Array.Empty<DisplayInfo>();

    public IReadOnlyList<DisplayInfo> SecondaryScreens { get; private set; } = Array.Empty<DisplayInfo>();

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
        var monitors = new List<(string DeviceName, ScreenRect Rect, bool IsPrimary, int Dpi)>();

        NativeMethods.EnumDisplayMonitors(
            IntPtr.Zero,
            IntPtr.Zero,
            (hMonitor, _, _, _) =>
            {
                var info = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
                if (NativeMethods.GetMonitorInfoEx(hMonitor, ref info))
                {
                    var r = info.rcMonitor;
                    monitors.Add((
                        info.szDevice,
                        new ScreenRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top),
                        (info.dwFlags & MONITORINFOF_PRIMARY) != 0,
                        ReadMonitorDpi(hMonitor, (info.dwFlags & MONITORINFOF_PRIMARY) != 0)));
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

        Screens = monitors
            .Where(m => !m.Rect.IsEmpty)
            .Select(m => new DisplayInfo(
                m.DeviceName,
                DescribeDevice(m.DeviceName),
                m.Rect,
                m.IsPrimary,
                m.Dpi))
            .ToList();

        SecondaryScreens = Screens.Where(d => !d.IsPrimary).ToList();

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 读某块显示器的 DPI。
    ///
    /// 主屏额外与 <c>GetDpiForSystem</c> 取较大值：光标位图按主屏缩放绘制，
    /// 留白宁可多留一点也不能漏（见 docs/design/13-cursor-boundary-and-layout.md）。
    /// </summary>
    private static int ReadMonitorDpi(IntPtr hMonitor, bool isPrimary)
    {
        var dpi = 0;
        try
        {
            if (NativeMethods.GetDpiForMonitor(hMonitor, 0, out var dpiX, out _) == 0 && dpiX > 0)
            {
                dpi = (int)dpiX;
            }
        }
        catch (Exception)
        {
            // shcore 不可用（极老的系统）时退回 96。
        }

        if (isPrimary)
        {
            try
            {
                var system = (int)NativeMethods.GetDpiForSystem();
                if (system > dpi)
                {
                    dpi = system;
                }
            }
            catch (Exception)
            {
                // 忽略。
            }
        }

        return dpi > 0 ? dpi : 96;
    }

    /// <summary>显示器友好描述（型号）；拿不到时回退到设备名。</summary>
    private static string DescribeDevice(string deviceName)
    {
        try
        {
            var device = new NativeMethods.DISPLAY_DEVICE
            {
                cb = Marshal.SizeOf<NativeMethods.DISPLAY_DEVICE>(),
            };

            if (NativeMethods.EnumDisplayDevices(deviceName, 0, ref device, 0)
                && !string.IsNullOrWhiteSpace(device.DeviceString))
            {
                return device.DeviceString.Trim();
            }
        }
        catch (Exception)
        {
            // 拿不到描述不影响接管（id 仍然可用），忽略。
        }

        return deviceName;
    }
}
