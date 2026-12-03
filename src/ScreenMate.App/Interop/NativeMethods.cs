using System.Text;
using System.Runtime.InteropServices;

namespace ScreenMate.App.Interop;

internal static class NativeMethods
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

    /// <summary>窗口不接收焦点（点它不会把当前窗口切走）。</summary>
    public const long WS_EX_NOACTIVATE = 0x08000000;

    /// <summary>工具窗口：不进任务栏、不进 Alt+Tab。</summary>
    public const long WS_EX_TOOLWINDOW = 0x00000080;

    /// <summary>鼠标点击穿透（浮窗只做展示，不能挡住下面的托盘图标）。</summary>
    public const long WS_EX_TRANSPARENT = 0x00000020;

    /// <summary>MonitorFromPoint：取离该点最近的显示器。</summary>
    public const uint MONITOR_DEFAULTTONEAREST = 2;

    // ---- DWM（系统材质 / 圆角 / 深色模式）-------------------------------------

    /// <summary>DWMWA_USE_IMMERSIVE_DARK_MODE：窗口是否用深色模式（决定 Acrylic 是深是浅）。</summary>
    public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    /// <summary>DWMWA_WINDOW_CORNER_PREFERENCE：圆角偏好。</summary>
    public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

    /// <summary>DWMWA_SYSTEMBACKDROP_TYPE：系统背景材质（Windows 11 22H2+）。</summary>
    public const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    /// <summary>圆角偏好：小圆角。</summary>
    public const int DWMWCP_ROUND_SMALL = 3;

    /// <summary>圆角偏好：默认圆角（半径跟系统走）。</summary>
    public const int DWMWCP_ROUND = 2;

    /// <summary>背景材质：无。</summary>
    public const int DWMSBT_NONE = 1;

    /// <summary>背景材质：云母（Mica，主窗口用）。</summary>
    public const int DWMSBT_MAINWINDOW = 2;

    /// <summary>背景材质：亚克力（Acrylic，临时窗口/浮层用 → 与系统气泡观感一致）。</summary>
    public const int DWMSBT_TRANSIENTWINDOW = 3;

    /// <summary>设置窗口属性（DWM）。返回 0 = 成功。</summary>
    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>读回窗口属性（DWM）。返回 0 = 成功。</summary>
    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    /// <summary>DWM 边框扩展（用来拿到 DWM 的窗口阴影）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct MARGINS
    {
        public int cxLeftWidth;
        public int cxRightWidth;
        public int cyTopHeight;
        public int cyBottomHeight;
    }

    /// <summary>把 DWM 边框扩展到客户区（1px 透明边框 → DWM 画阴影）。</summary>
    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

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

    /// <summary>SW_SHOWMAXIMIZED：最大化显示状态（还原时用它判断该不该插手尺寸）。</summary>
    public const int SW_SHOWMAXIMIZED = 3;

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

    public delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr lRect, IntPtr lParam);

    /// <summary>
    /// GetCursorInfo 的结构。
    ///
    /// 注意：原生 <c>sizeof(CURSORINFO)</c> = 24（cbSize + flags + HCURSOR + POINT），
    /// 并没有文档里写的 fScreenSave 字段 —— 多写一个字段会让 cbSize 变成 32，
    /// GetCursorInfo 直接返回 ERROR_INVALID_PARAMETER（静默失败，真机实测过）。
    ///
    /// v1.5.1 之前这里**漏了 flags 字段**（结构只有 20 字节）→ GetCursorInfo 一直失败，
    /// 拿不到屏幕上真实的光标句柄（只能退而用 GetCursor，那拿到的是本线程的光标，不一定对）。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct CURSORINFO
    {
        public int cbSize;

        /// <summary>CURSOR_SHOWING(1) = 光标当前可见。</summary>
        public int flags;

        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    /// <summary>BITMAPINFOHEADER（GetDIBits 用）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public int biSize;
        public int biWidth;
        public int biHeight;
        public short biPlanes;
        public short biBitCount;
        public int biCompression;
        public int biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public int biClrUsed;
        public int biClrImportant;
    }

    /// <summary>BITMAPINFO（BI_RGB 时不需要调色板，带一个占位色即可）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public int bmiColors;
    }

    /// <summary>
    /// GetIconInfo 的结构：AND 掩码位图 + 颜色位图 + 热点位置。
    ///
    /// 字段顺序必须与 Win32 一致（hbmMask, hbmColor, xHotspot, yHotspot，共 24 字节）。
    /// v1.5.1 之前这里写的是 Win3.1 的老布局（fIcon 在前），字段整体错位 →
    /// <c>GetIconInfo</c> 回来的值全被读错，<c>GetObject</c> 拿不到位图 →
    /// 光标墨迹**从来没读到过**，保守模式的内缩量一直退化成兜底的 64px。
    ///
    /// <para>末尾特意垫了 16 字节：万一某个系统版本（或 API 垫片层）往这个结构里多写，
    /// 也不会越过我们分配的缓冲去踩堆 —— 一个野句柄 + 越界写就能让进程吃一个
    /// <c>AccessViolationException</c>（默认 catch 不到，进程直接消失）。</para>
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ICONINFO
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fIcon;

        public int xHotspot;
        public int yHotspot;

        public IntPtr hbmMask;
        public IntPtr hbmColor;

        /// <summary>尾部填充（不参与语义，只为兜住越界写）。</summary>
        public int Reserved0;
        public int Reserved1;
        public int Reserved2;
        public int Reserved3;
    }

    /// <summary>GetObject 取到的位图信息（用来读光标位图尺寸）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorInfo(out CURSORINFO info);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO info);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern IntPtr GetObject(IntPtr hObject, int nBytes, out BITMAP pv);

    /// <summary>
    /// 取当前显示的光标句柄。
    ///
    /// 为什么不用 <c>GetCursorInfo</c> 的 hCursor：它给的是**调用线程**的光标，
    /// 我们这种「不自己设置光标」的进程拿到的是空句柄；<c>GetCursor</c> 拿到的才是屏幕上那个。
    /// </summary>
    [DllImport("user32.dll")]
    public static extern IntPtr GetCursor();

    /// <summary>提高系统定时器精度到 1ms（退出时用 timeEndPeriod 还原）。</summary>
    [DllImport("winmm.dll")]
    public static extern uint timeBeginPeriod(uint uPeriod);

    /// <summary>还原系统定时器精度。</summary>
    [DllImport("winmm.dll")]
    public static extern uint timeEndPeriod(uint uPeriod);

    /// <summary>放大 API 的窗口类名（内置类）。</summary>
    public const string WcMagnifier = "Magnifier";

    /// <summary>
    /// 设置当前线程的光标形状（传 NULL = 不画光标）。
    /// 只能在**有窗口的那个线程**调用才会影响屏幕上显示的光标。
    /// </summary>
    [DllImport("user32.dll")]
    public static extern IntPtr SetCursor(IntPtr hCursor);

    /// <summary>CURSOR_SHOWING：系统光标当前是否可见。</summary>
    public const int CURSOR_SHOWING = 1;

    /// <summary>系统光标当前是否可见（false = 被隐藏了）。</summary>
    public static bool IsSystemCursorVisible()
    {
        try
        {
            var info = new CURSORINFO
            {
                cbSize = System.Runtime.InteropServices.Marshal.SizeOf<CURSORINFO>(),
            };

            return GetCursorInfo(out info) && (info.flags & CURSOR_SHOWING) != 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>取系统标准光标句柄（诊断用；IDC_ARROW=32512 等）。</summary>
    [DllImport("user32.dll")]
    public static extern IntPtr LoadCursor(IntPtr hInstance, IntPtr lpCursorName);

    /// <summary>取屏幕 DC（读位图用）。</summary>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    /// <summary>
    /// 读位图的像素。
    /// <paramref name="biBitCount"/> 给 1 就是读 AND 掩码（形状），给 32 就是读颜色位图。
    /// </summary>
    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern int GetDIBits(
        IntPtr hdc,
        IntPtr hbm,
        uint uStartScan,
        uint cLines,
        byte[] lpvBits,
        ref BITMAPINFO lpbmi,
        uint biUsage);

    /// <summary>系统 DPI（主屏的缩放；多屏异缩放时以主屏为准）。</summary>
    [DllImport("user32.dll")]
    public static extern uint GetDpiForSystem();

    /// <summary>某块显示器的有效 DPI（shcore；MDT_EFFECTIVE_DPI = 0）。</summary>
    [DllImport("shcore.dll")]
    public static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ClipCursor(ref RECT rect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetClipCursor(out RECT rect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetCursorPos(int x, int y);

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
    public static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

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

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT placement);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT placement);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowText(IntPtr hWnd, System.Text.StringBuilder text, int maxCount);

    // ── GDI（接缝裁剪变体的位图构建，docs/design/21）────────────────────

    /// <summary>创建 DIB 段（裁剪变体的像素缓冲）。</summary>
    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern IntPtr CreateDIBSection(
        IntPtr hdc,
        ref BITMAPINFO pbmi,
        uint usage,
        out IntPtr ppvBits,
        IntPtr hSection,
        uint offset);

    /// <summary>删除 GDI 对象。</summary>
    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteObject(IntPtr ho);

    // ── 放大 API（全局隐藏/恢复系统光标）────────────────────────────────────

    /// <summary>初始化放大运行库（调用 MagShowSystemCursor 前必须先调）。</summary>
    [DllImport("magnification.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool MagInitialize();

    /// <summary>释放放大运行库。</summary>
    [DllImport("magnification.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool MagUninitialize();

    /// <summary>全局显示/隐藏系统光标（状态是全局的，不按进程计数）。</summary>
    [DllImport("magnification.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool MagShowSystemCursor(bool fShowCursor);

    // ── 看门狗子进程（崩溃时光标恢复）──────────────────────────────────────

    /// <summary>PROCESS_SYNCHRONIZE：只等待句柄，不给别的权限。</summary>
    public const uint PROCESS_SYNCHRONIZE = 0x00100000;

    /// <summary>打开进程（只用于等它退出）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    /// <summary>等待对象（WAIT_OBJECT_0 = 0）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    /// <summary>等待结果：对象已 signaled。</summary>
    public const uint WAIT_OBJECT_0 = 0;

    /// <summary>等待结果：超时。</summary>
    public const uint WAIT_TIMEOUT = 258;

    /// <summary>关闭句柄。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseHandle(IntPtr hObject);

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

    /// <summary>取离某点最近的显示器（配合 GetMonitorInfo 拿工作区）。</summary>
    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int index);

    // ── 鼠标输入代理（docs/archive/18-mouse-input-proxy.md）────────────────────

    /// <summary>把鼠标捕获到指定窗口（所有鼠标输入都送到它）。</summary>
    [DllImport("user32.dll")]
    public static extern IntPtr SetCapture(IntPtr hWnd);

    /// <summary>释放鼠标捕获。</summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ReleaseCapture();

    /// <summary>取当前捕获鼠标的窗口。</summary>
    [DllImport("user32.dll")]
    public static extern IntPtr GetCapture();

    /// <summary>取指定点下的窗口。</summary>
    [DllImport("user32.dll")]
    public static extern IntPtr WindowFromPoint(POINT point);

    /// <summary>屏幕坐标 → 客户区坐标。</summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

    /// <summary>客户区坐标 → 屏幕坐标。</summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    /// <summary>创建光标（AND/XOR 掩码，全 0xFF/0x00 = 全透明）。</summary>
    [DllImport("user32.dll")]
    public static extern IntPtr CreateCursor(
        IntPtr hInst, int xHotspot, int yHotspot, int nWidth, int nHeight,
        byte[] pvANDPlane, byte[] pvXORPlane);

    /// <summary>
    /// 复制图标/光标。
    ///
    /// **注意：`CopyCursor` 在 user32.dll 里根本没有导出**（2026-11-29 真机导出表实测，
    /// 调用直接抛 <c>EntryPointNotFoundException</c>）。历史代码里的 CopyCursor 全部在
    /// try/catch 里被静默吞掉 → 透明替换实验其实**一次都没换成功过**
    /// （docs/design/21 §二）。必须用 <c>CopyIcon</c>（官方文档：复制图标或光标）。
    /// </summary>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr CopyIcon(IntPtr hIcon);

    /// <summary>销毁光标。</summary>
    [DllImport("user32.dll")]
    public static extern bool DestroyCursor(IntPtr hCursor);

    /// <summary>替换系统光标（全局！进程崩了要靠看门狗恢复）。</summary>
    [DllImport("user32.dll")]
    public static extern bool SetSystemCursor(IntPtr hcur, uint id);

    /// <summary>OCR_NORMAL：普通选择箭头。</summary>
    public const uint OCR_NORMAL = 32512;

    /// <summary>OCR_IBEAM：文本选择。</summary>
    public const uint OCR_IBEAM = 32513;

    /// <summary>OCR_HAND：链接手型。</summary>
    public const uint OCR_HAND = 32649;

    /// <summary>OCR_WAIT：忙碌。</summary>
    public const uint OCR_WAIT = 32514;

    /// <summary>OCR_CROSS：精度选择。</summary>
    public const uint OCR_CROSS = 32515;

    /// <summary>OCR_SIZENWSE：对角调整。</summary>
    public const uint OCR_SIZENWSE = 32642;

    /// <summary>OCR_SIZENESW：对角调整。</summary>
    public const uint OCR_SIZENESW = 32643;

    /// <summary>OCR_SIZEWE：水平调整。</summary>
    public const uint OCR_SIZEWE = 32644;

    /// <summary>OCR_SIZENS：垂直调整。</summary>
    public const uint OCR_SIZENS = 32645;

    /// <summary>OCR_SIZEALL：移动。</summary>
    public const uint OCR_SIZEALL = 32646;

    /// <summary>OCR_NO：不可用。</summary>
    public const uint OCR_NO = 32648;

    /// <summary>OCR_APPSTARTING：后台运行。</summary>
    public const uint OCR_APPSTARTING = 32650;

    /// <summary>全部系统光标槽位（接缝裁剪要快照/替换/还原的清单）。</summary>
    public static readonly uint[] SystemCursorIds =
    {
        OCR_NORMAL, OCR_IBEAM, OCR_WAIT, OCR_CROSS,
        OCR_SIZENWSE, OCR_SIZENESW, OCR_SIZEWE, OCR_SIZENS,
        OCR_SIZEALL, OCR_NO, OCR_HAND, OCR_APPSTARTING,
    };

    /// <summary>由 ICONINFO 创建图标/光标（fIcon=false 时光标；用于把裁剪后的像素造成光标句柄）。</summary>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr CreateIconIndirect(ref ICONINFO iconInfo);

    /// <summary>SPI_SETCURSORS：把全部系统光标重置为注册表默认（崩溃后的一键恢复）。</summary>
    public const uint SPI_SETCURSORS = 0x0057;

    /// <summary>系统参数设置（SPI_SETCURSORS 恢复光标用）。</summary>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);
}
