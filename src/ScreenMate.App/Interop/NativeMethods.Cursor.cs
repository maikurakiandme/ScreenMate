using System;
using System.Runtime.InteropServices;

namespace ScreenMate.App.Interop;

/// <summary>
/// Win32 互操作声明（光标：裁剪（ClipCursor）、度量（GetIconInfo/GetObject）、接缝裁剪的系统光标槽位替换与还原、全局显示/隐藏）。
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

    /// <summary>
    /// 设置当前线程的光标形状（传 NULL = 不画光标）。
    /// 只能在**有窗口的那个线程**调用才会影响屏幕上显示的光标。
    /// </summary>
    [DllImport("user32.dll")]
    public static extern IntPtr SetCursor(IntPtr hCursor);

    /// <summary>取系统标准光标句柄（诊断用；IDC_ARROW=32512 等）。</summary>
    [DllImport("user32.dll")]
    public static extern IntPtr LoadCursor(IntPtr hInstance, IntPtr lpCursorName);

    /// <summary>CURSOR_SHOWING：系统光标当前是否可见。</summary>
    public const int CURSOR_SHOWING = 1;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ClipCursor(ref RECT rect);

    /// <summary>
    /// 解除裁剪的重载：必须传 NULL（IntPtr.Zero）——传全零矩形是错的，
    /// 传「整个虚拟桌面」也只是等价（tools/emergency/release-cursor.ps1 的实测记录）。
    /// </summary>
    [DllImport("user32.dll", SetLastError = true, EntryPoint = "ClipCursor")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ClipCursor(IntPtr rect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetClipCursor(out RECT rect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetCursorPos(int x, int y);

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
}
