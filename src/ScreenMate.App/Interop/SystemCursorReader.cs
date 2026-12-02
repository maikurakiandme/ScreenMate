using System.Runtime.InteropServices;

namespace ScreenMate.App.Interop;

/// <summary>
/// 读取当前系统光标的位图（GetCursorInfo → GetIconInfo → GetObject → GetDIBits）。
///
/// 为什么需要它：<c>ClipCursor</c> 只约束热点位置，不管光标**图像**画到哪。
/// 接缝裁剪（docs/design/21）要把光标位图在接缝侧裁透明、再造出裁剪变体，
/// 就得拿到光标长什么样：位图像素 + 热点位置 + 墨迹（不透明像素）范围。
///
/// <para><b>三个必须记住的坑</b>（都是真机踩出来的）：
/// ① <c>GetIconInfo</c> 在本机填的是 **32 字节的老布局**
///    （fIcon / xHotspot / yHotspot / [填充] / hbmMask / hbmColor），
///    不是文档里那套 24 字节的现代布局 → 结构体字段顺序必须跟本机实测的走；
/// ② 1bpp 的 DIB 是 **MSB 优先**（最左边的像素在字节高位），按 LSB 读会把形状水平镜像；
/// ③ 光标高度有两种形态：32 位彩色光标的掩码是 1× 高，单色光标的掩码是「AND+XOR」2× 高
///    → 有颜色位图时用颜色位图的高度，没有才取掩码高度的一半。
/// </para>
///
/// <para><b>④ GetIconInfo 会新建两张位图，必须 DeleteObject</b>（2026-12-02 真机事故）：
/// MSDN 明写「the calling application must manage these bitmaps and delete them with
/// DeleteObject」。不删 → 每次读光标位图漏 2 个 GDI 对象；光标度量 200ms 采一次样
/// → 约 10 个/秒 → 17 分钟打满 10000 个 GDI 对象 → 托盘右键菜单画不出来、
/// 托盘信息区变白板、进程崩掉（docs/design/28）。</para>
/// </summary>
public static class SystemCursorReader
{
    /// <summary>光标位图的合理上限（物理像素）：超过就当成野数据。</summary>
    private const int MaxCursorSize = 512;

    /// <summary>上次读取失败的原因（给日志用；成功时为 null）。</summary>
    public static string? LastFailureReason { get; private set; }

    /// <summary>读取当前光标位图（拿不到返回 null）。</summary>
    public static CursorImage? ReadCurrent()
    {
        LastFailureReason = null;

        var handle = GetCurrentHandle();
        if (handle == IntPtr.Zero)
        {
            LastFailureReason = "取不到光标句柄（GetCursorInfo / GetCursor 都是空）";
            return null;
        }

        return Read(handle);
    }

    /// <summary>读取指定光标句柄的位图（拿不到返回 null）。</summary>
    /// <summary>
    /// 取屏幕上正在显示的光标句柄。
    ///
    /// 先用 GetCursorInfo：它给的是**屏幕上正在显示**的那个光标句柄（全局状态）。
    /// v1.5.1 之前用 GetCursor()，理由是「GetCursorInfo 给的是调用线程的光标、我们是空句柄」——
    /// 那个结论其实是因为 CURSORINFO 结构体缺了 flags 字段，GetCursorInfo 一直在静默失败。
    /// GetCursor() 拿的是本线程的光标：读位图的线程（16ms 循环所在的池线程）根本没有窗口 → 拿不准。
    /// </summary>
    public static IntPtr GetCurrentHandle()
    {
        try
        {
            var info = new NativeMethods.CURSORINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.CURSORINFO>(),
            };

            // hCursor 可能是空（光标暂处于隐藏态，flags=0）→ 退到 GetCursor 再试一次，
            // 两个都空才认戟（2026-11-29 真机实测：隐藏态时 GetCursorInfo 给的是空句柄）。
            if (NativeMethods.GetCursorInfo(out info) && info.hCursor != IntPtr.Zero)
            {
                return info.hCursor;
            }
        }
        catch (Exception)
        {
            // 读不到就退到 GetCursor。
        }

        return NativeMethods.GetCursor();
    }

    public static CursorImage? Read(IntPtr hCursor)
    {
        if (hCursor == IntPtr.Zero)
        {
            return null;
        }

        if (!NativeMethods.GetIconInfo(hCursor, out var icon) || icon.hbmMask == IntPtr.Zero)
        {
            LastFailureReason = $"GetIconInfo 失败或掩码为空（mask=0x{icon.hbmMask.ToInt64():X}）";
            return null;
        }

        try
        {
            return ReadBitmaps(icon);
        }
        finally
        {
            // GetIconInfo 会**新建** hbmMask / hbmColor 两张位图（MSDN 明确写了
            // “The calling application must manage these bitmaps and delete them with
            // DeleteObject when they are no longer necessary.”）。
            //
            // 不删的后果（2026-12-02 真机事故）：光标度量每 200ms 采一次样 → 每次漏 2 个 GDI 对象
            // → 约 10 个/秒 → 17 分钟就把进程的 10000 个 GDI 对象打满 →
            // 托盘右键菜单画不出来（ToolStrip.OnPaint 抛 ExternalException）、
            // 托盘信息区变白板（WPF 渲染目标 GetDC 失败）、最后进程崩掉。
            DeleteIconBitmaps(icon);
        }
    }

    /// <summary>读回 GetIconInfo 给的两张位图（掩码 + 颜色），合成成像素。</summary>
    private static CursorImage? ReadBitmaps(NativeMethods.ICONINFO icon)
    {
        if (NativeMethods.GetObject(icon.hbmMask, Marshal.SizeOf<NativeMethods.BITMAP>(), out var maskInfo) == IntPtr.Zero)
        {
            LastFailureReason = $"GetObject 取不到掩码位图（handle=0x{icon.hbmMask.ToInt64():X}）";
            return null;
        }

        var maskWidth = Math.Abs(maskInfo.bmWidth);
        var maskHeight = Math.Abs(maskInfo.bmHeight);
        if (!IsSaneSize(maskWidth) || !IsSaneSize(maskHeight))
        {
            LastFailureReason = $"光标位图尺寸异常（{maskWidth}x{maskHeight}）";
            return null;
        }

        // 颜色位图（32 位彩色光标才有；单色光标没有）。
        var colorWidth = 0;
        var colorHeight = 0;
        var colorStride = 0;
        if (icon.hbmColor != IntPtr.Zero
            && NativeMethods.GetObject(icon.hbmColor, Marshal.SizeOf<NativeMethods.BITMAP>(), out var colorInfo) != IntPtr.Zero)
        {
            colorWidth = Math.Abs(colorInfo.bmWidth);
            colorHeight = Math.Abs(colorInfo.bmHeight);
            colorStride = RowStride(colorInfo.bmWidthBytes, colorWidth);
        }

        // 光标高度：颜色位图的高度就是光标高度（掩码可能是双倍高的 AND+XOR）。
        // 没有颜色位图（单色光标）时，掩码高度的一半才是光标高度。
        var cursorHeight = colorHeight > 0 && colorHeight <= maskHeight ? colorHeight : maskHeight / 2;
        if (cursorHeight <= 0)
        {
            cursorHeight = maskHeight;
        }

        var maskStride = RowStride(maskInfo.bmWidthBytes, maskWidth);
        if (maskStride <= 0)
        {
            LastFailureReason = $"掩码行宽异常（bmWidthBytes={maskInfo.bmWidthBytes}）";
            return null;
        }

        var hdc = NativeMethods.GetDC(IntPtr.Zero);
        try
        {
            // 双倍高的掩码只取前 N 行（AND 部分）。
            var maskRows = Math.Min(maskHeight, cursorHeight);
            var maskBuffer = new byte[maskStride * maskRows];
            var maskInfo32 = new NativeMethods.BITMAPINFO
            {
                bmiHeader = new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = 40,
                    biWidth = maskWidth,
                    biHeight = -maskRows, // 负数 = 自上而下
                    biPlanes = 1,
                    biBitCount = 1,
                    biCompression = 0,
                },
            };

            if (NativeMethods.GetDIBits(hdc, icon.hbmMask, 0, (uint)maskRows, maskBuffer, ref maskInfo32, 0) == 0)
            {
                LastFailureReason = $"GetDIBits 读掩码失败（{maskWidth}x{maskHeight}）";
                return null;
            }

            byte[]? colorBuffer = null;
            if (colorWidth == maskWidth && colorHeight == cursorHeight && colorStride > 0)
            {
                var buffer = new byte[colorStride * colorHeight];
                var colorInfo32 = new NativeMethods.BITMAPINFO
                {
                    bmiHeader = new NativeMethods.BITMAPINFOHEADER
                    {
                        biSize = 40,
                        biWidth = colorWidth,
                        biHeight = -colorHeight,
                        biPlanes = 1,
                        biBitCount = 32,
                        biCompression = 0,
                    },
                };

                if (NativeMethods.GetDIBits(hdc, icon.hbmColor, 0, (uint)colorHeight, buffer, ref colorInfo32, 0) != 0)
                {
                    colorBuffer = buffer;
                }
            }

            return Compose(maskWidth, cursorHeight, icon, maskBuffer, maskStride, colorBuffer, colorStride);
        }
        finally
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, hdc);
        }
    }

    /// <summary>把颜色位图与 AND 掩码合成成一张预乘 alpha 的 BGRA 位图。</summary>
    private static CursorImage Compose(
        int width,
        int height,
        NativeMethods.ICONINFO icon,
        byte[] maskBuffer,
        int maskStride,
        byte[]? colorBuffer,
        int colorStride)
    {
        // 颜色位图自带 alpha（32 位光标）时以 alpha 为准；否则用 AND 掩码定义形状。
        var alphaDriven = false;
        if (colorBuffer is not null)
        {
            for (var i = 3; i < colorBuffer.Length; i += 4)
            {
                if (colorBuffer[i] != 255)
                {
                    alphaDriven = true;
                    break;
                }
            }
        }

        var pixels = new byte[width * height * 4];
        var minX = int.MaxValue;
        var minY = int.MaxValue;
        var maxX = int.MinValue;
        var maxY = int.MinValue;

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var index = (y * width + x) * 4;

                // 1bpp DIB 是 **MSB 优先**（最左边的像素在字节的高位），
                // 按 LSB 读会把形状水平镜像 → 墨迹范围整个错位。
                var maskBit = (maskBuffer[y * maskStride + (x >> 3)] >> (7 - (x & 7))) & 1;

                byte alpha;
                byte r;
                byte g;
                byte b;

                if (colorBuffer is null)
                {
                    // 单色光标：掩码的 1 位 = 墨迹（系统画成黑色）。
                    alpha = maskBit != 0 ? (byte)255 : (byte)0;
                    r = 0;
                    g = 0;
                    b = 0;
                }
                else if (alphaDriven)
                {
                    // 32 位带 alpha 的光标：alpha 说话，掩码（全 0）忽略。
                    var colorIndex = y * colorStride + (x * 4);
                    alpha = colorBuffer[colorIndex + 3];
                    b = colorBuffer[colorIndex];
                    g = colorBuffer[colorIndex + 1];
                    r = colorBuffer[colorIndex + 2];
                }
                else
                {
                    // 不透明的颜色位图 + 形状掩码：光标的 AND 掩码里 1 位 = 墨迹。
                    alpha = maskBit != 0 ? (byte)255 : (byte)0;
                    var colorIndex = y * colorStride + (x * 4);
                    b = colorBuffer[colorIndex];
                    g = colorBuffer[colorIndex + 1];
                    r = colorBuffer[colorIndex + 2];
                }

                if (alpha > 8)
                {
                    minX = Math.Min(minX, x);
                    minY = Math.Min(minY, y);
                    maxX = Math.Max(maxX, x);
                    maxY = Math.Max(maxY, y);
                }

                // 预乘 alpha（ULW_ALPHA 要求预乘）。
                pixels[index] = (byte)((r * alpha) / 255);
                pixels[index + 1] = (byte)((g * alpha) / 255);
                pixels[index + 2] = (byte)((b * alpha) / 255);
                pixels[index + 3] = alpha;
            }
        }

        var hotspotX = Math.Clamp(icon.xHotspot, 0, width - 1);
        var hotspotY = Math.Clamp(icon.yHotspot, 0, height - 1);

        var inkLeft = 0;
        var inkRight = 0;
        var inkUp = 0;
        var inkDown = 0;
        if (maxX >= minX && maxY >= minY)
        {
            inkLeft = Math.Max(0, hotspotX - minX);
            inkRight = Math.Max(0, maxX - hotspotX);
            inkUp = Math.Max(0, hotspotY - minY);
            inkDown = Math.Max(0, maxY - hotspotY);
        }

        return new CursorImage(width, height, hotspotX, hotspotY, pixels)
        {
            InkLeft = inkLeft,
            InkRight = inkRight,
            InkUp = inkUp,
            InkDown = inkDown,
        };
    }

    /// <summary>尺寸是否在合理范围内（野数据会让后续 GDI 调用踩内存）。</summary>
    private static bool IsSaneSize(int value) => value > 0 && value <= MaxCursorSize;

    /// <summary>
    /// 释放 GetIconInfo 新建的两张位图。
    ///
    /// <para><b>为什么必须删</b>：GetIconInfo 每次调用都**新建** hbmMask / hbmColor，
    /// 由调用方负责 DeleteObject（MSDN 明写）。不删就是每次漏 2 个 GDI 对象 ——
    /// 见 <see cref="Read"/> 的注释（真机事故：GDI 对象打满 → 菜单画不出来 → 崩溃）。</para>
    ///
    /// <para><b>为什么不会误删系统的位图</b>：GetIconInfo 给的是**副本**，
    /// 与光标资源本身无关（光标照常显示）。</para>
    /// </summary>
    private static void DeleteIconBitmaps(NativeMethods.ICONINFO icon)
    {
        TryDelete(icon.hbmMask);
        TryDelete(icon.hbmColor);
    }

    /// <summary>删一张位图（失败就算了：不能因为清理失败把异常抛进读取路径）。</summary>
    private static void TryDelete(IntPtr bitmap)
    {
        if (bitmap == IntPtr.Zero)
        {
            return;
        }

        try
        {
            NativeMethods.DeleteObject(bitmap);
        }
        catch (Exception)
        {
            // 清理失败不影响读图结果。
        }
    }

    /// <summary>
    /// 位图行宽（字节）：优先用 GetObject 给的 bmWidthBytes，
    /// 没有就用 1bpp 的标准算法兜底。
    /// </summary>
    private static int RowStride(int reportedStride, int width)
    {
        if (reportedStride > 0 && reportedStride <= MaxCursorSize * 4)
        {
            return reportedStride;
        }

        return ((width + 31) / 32) * 4;
    }
}
