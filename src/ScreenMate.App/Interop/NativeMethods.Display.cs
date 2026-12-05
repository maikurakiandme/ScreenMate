using System;
using System.Runtime.InteropServices;

namespace ScreenMate.App.Interop;

/// <summary>
/// Win32 互操作声明（显示器拓扑与 DPI：枚举显示器、取工作区、有效 DPI、虚拟屏幕度量）。
///
/// <para>按主题拆成多个 partial 文件（2026-12-04）：原来单文件 637 行、63 个 DllImport，
/// 谁都不愿读也难改；拆开后每个主题能单独看。调用点零改动（partial 类，成员仍属同一个类）。</para>
///
/// <para><b>成员上面的注释是资产</b>：结构体布局、参数语义、踩过的坑都写在那里，改之前先读 —— v1.5.1 的三个隐形 bug（ICONINFO / CURSORINFO 布局写错导致光标墨迹从来没读到过）就是没读注释改出来的。</para>
///
/// <para>2026-12-04 同时清掉了 22 个无人引用的声明（鼠标输入代理、DWM 浮窗材质、
/// timeBeginPeriod 等，都是已作废方案的残留）——留着只会被误用。</para>
/// </summary>
internal static partial class NativeMethods
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    /// <summary>带设备名的显示器信息（szDevice 形如 \\.\DISPLAY2）。</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    /// <summary>显示适配器/监视器设备信息（EnumDisplayDevices 用）。</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DISPLAY_DEVICE
    {
        public int cb;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;

        public int StateFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    public delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr lRect, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clipRect, MonitorEnumProc callback, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfo")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMonitorInfoEx(IntPtr hMonitor, ref MONITORINFOEX info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplayDevices(
        string deviceName,
        int deviceIndex,
        ref DISPLAY_DEVICE displayDevice,
        uint flags);

    /// <summary>系统 DPI（主屏的缩放；多屏异缩放时以主屏为准）。</summary>
    [DllImport("user32.dll")]
    public static extern uint GetDpiForSystem();

    /// <summary>某块显示器的有效 DPI（shcore；MDT_EFFECTIVE_DPI = 0）。</summary>
    [DllImport("shcore.dll")]
    public static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    /// <summary>取离某点最近的显示器（配合 GetMonitorInfo 拿工作区）。</summary>
    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int index);
}
