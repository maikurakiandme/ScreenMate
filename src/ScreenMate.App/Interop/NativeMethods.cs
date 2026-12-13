using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ScreenMate.App.Interop;

/// <summary>
/// Win32 互操作声明（窗口与通用结构：RECT / POINT、窗口搬运、z 序、样式读写、窗口文本与进程 id）。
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
    public const int SWP_NOSIZE = 0x0001;

    public const int SWP_NOMOVE = 0x0002;

    public const int SWP_NOZORDER = 0x0004;

    public const int SWP_NOACTIVATE = 0x0010;

    public const int SWP_SHOWWINDOW = 0x0040;

    public const int SWP_NOOWNERZORDER = 0x0200;

    public const int SM_XVIRTUALSCREEN = 76;

    public const int SM_YVIRTUALSCREEN = 77;

    public const int SM_CXVIRTUALSCREEN = 78;

    public const int SM_CYVIRTUALSCREEN = 79;

    public static readonly IntPtr HWND_TOP = IntPtr.Zero;

    public static readonly IntPtr HWND_TOPMOST = new(-1);

    public static readonly IntPtr HWND_NOTOPMOST = new(-2);

    public const int GWL_EXSTYLE = -20;

    public const long WS_EX_TOPMOST = 0x00000008;

    /// <summary>工具窗口：不进任务栏、不进 Alt+Tab。</summary>
    public const long WS_EX_TOOLWINDOW = 0x00000080;

    /// <summary>SW_SHOWMAXIMIZED：最大化显示状态（还原时用它判断该不该插手尺寸）。</summary>
    public const int SW_SHOWMAXIMIZED = 3;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    /// <summary>窗口位置与显示状态（用于托管窗口的还原）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT placement);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT placement);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowText(IntPtr hWnd, System.Text.StringBuilder text, int maxCount);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int index, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int index, int dwNewLong);

    /// <summary>读取窗口样式（32/64 位都正确）。</summary>
    public static IntPtr GetWindowLongPtr(IntPtr hWnd, int index)
        => IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, index) : new IntPtr(GetWindowLong32(hWnd, index));

    /// <summary>写回窗口样式（32/64 位都正确）。</summary>
    public static void SetWindowLongPtr(IntPtr hWnd, int index, IntPtr dwNewLong)
    {
        if (IntPtr.Size == 8)
        {
            SetWindowLongPtr64(hWnd, index, dwNewLong);
        }
        else
        {
            SetWindowLong32(hWnd, index, dwNewLong.ToInt32());
        }
    }

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();
}
