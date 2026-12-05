using System;
using System.Runtime.InteropServices;

namespace ScreenMate.App.Interop;

/// <summary>
/// Win32 互操作声明（GDI：读光标位图（GetDIBits）、建裁剪变体（CreateDIBSection）、释放对象（DeleteObject））。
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
}
