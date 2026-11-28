using System.Runtime.InteropServices;

namespace ScreenMate.App.Interop;

/// <summary>
/// 读取当前系统光标的位图（GetCursorInfo → GetIconInfo → GetDIBits）。
///
/// 为什么需要它：<c>ClipCursor</c> 只约束热点位置，不管光标**图像**画到哪。
/// 要自己画光标（自绘光标，见 docs/design/14-cursor-software-render.md），
/// 就得拿到光标长什么样：位图像素 + 热点位置 + 墨迹（不透明像素）范围。
/// </summary>
public static class SystemCursorReader
{
    /// <summary>读取当前光标位图（拿不到返回 null）。</summary>
    public static CursorImage? ReadCurrent()
    {
        // 用 GetCursor 而不是 GetCursorInfo：后者返回的是调用线程的光标句柄，
        // 我们这种不自己设置光标的进程拿到的是空句柄（会静默失败）。
        var handle = NativeMethods.GetCursor();
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        return Read(handle);
    }

    /// <summary>读取指定光标句柄的位图（拿不到返回 null）。</summary>
    public static CursorImage? Read(IntPtr hCursor)
    {
        if (hCursor == IntPtr.Zero)
        {
            return null;
        }

        if (!NativeMethods.GetIconInfo(hCursor, out var icon) || icon.hbmMask == IntPtr.Zero)
        {
            return null;
        }

        if (NativeMethods.GetObject(icon.hbmMask, Marshal.SizeOf<NativeMethods.BITMAP>(), out var maskInfo) == IntPtr.Zero)
        {
            return null;
        }

        var width = Math.Abs(maskInfo.bmWidth);
        var height = Math.Abs(maskInfo.bmHeight);
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        var hdc = NativeMethods.GetDC(IntPtr.Zero);
        try
        {
            // AND 掩码（1bpp，每行按 4 字节对齐）：光标的形状。
            var maskStride = ((width + 31) / 32) * 4;
            var maskBuffer = new byte[maskStride * height];
            var maskInfo32 = new NativeMethods.BITMAPINFO
            {
                bmiHeader = new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = 40,
                    biWidth = width,
                    biHeight = -height, // 负数 = 自上而下
                    biPlanes = 1,
                    biBitCount = 1,
                    biCompression = 0,
                },
            };

            if (NativeMethods.GetDIBits(hdc, icon.hbmMask, 0, (uint)height, maskBuffer, ref maskInfo32, 0) == 0)
            {
                return null;
            }

            // 颜色位图（32bpp；没有就是单色光标）。
            byte[]? colorBuffer = null;
            if (icon.hbmColor != IntPtr.Zero
                && NativeMethods.GetObject(icon.hbmColor, Marshal.SizeOf<NativeMethods.BITMAP>(), out var colorInfo) != IntPtr.Zero)
            {
                var colorWidth = Math.Abs(colorInfo.bmWidth);
                var colorHeight = Math.Abs(colorInfo.bmHeight);
                if (colorWidth == width && colorHeight == height)
                {
                    var buffer = new byte[width * height * 4];
                    var colorInfo32 = new NativeMethods.BITMAPINFO
                    {
                        bmiHeader = new NativeMethods.BITMAPINFOHEADER
                        {
                            biSize = 40,
                            biWidth = width,
                            biHeight = -height,
                            biPlanes = 1,
                            biBitCount = 32,
                            biCompression = 0,
                        },
                    };

                    if (NativeMethods.GetDIBits(hdc, icon.hbmColor, 0, (uint)height, buffer, ref colorInfo32, 0) != 0)
                    {
                        colorBuffer = buffer;
                    }
                }
            }

            return Compose(width, height, icon, maskBuffer, maskStride, colorBuffer);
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
        byte[]? colorBuffer)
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
                var maskBit = (maskBuffer[y * maskStride + (x >> 3)] >> (x & 7)) & 1;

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
                    alpha = colorBuffer[index + 3];
                    b = colorBuffer[index];
                    g = colorBuffer[index + 1];
                    r = colorBuffer[index + 2];
                }
                else
                {
                    // 不透明的颜色位图 + 形状掩码：光标的 AND 掩码里 1 位 = 墨迹。
                    alpha = maskBit != 0 ? (byte)255 : (byte)0;
                    b = colorBuffer[index];
                    g = colorBuffer[index + 1];
                    r = colorBuffer[index + 2];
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
}
