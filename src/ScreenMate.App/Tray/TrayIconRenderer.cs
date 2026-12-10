using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ScreenMate.Core.Themes;
using ScreenMate.Core.Tray;

namespace ScreenMate.App.Tray;

/// <summary>
/// 托盘图标渲染器：把 <see cref="TrayIconShape" /> 的几何栅格化成**跟随主题 / 强调色**的单色图标。
///
/// <para><b>形状在哪里</b>：纯几何在 Core 的 <see cref="TrayIconShape" />（与应用图标同一套轮廓：
/// 两块屏叠放 + 副屏笑脸；按尺寸分档），这里只负责把它画成位图 ——
/// 单色图标形状与配色完全解耦，几何可以单测（docs/design/40 §4.4）。</para>
///
/// <para><b>为什么不用静态 .ico</b>：静态位图不跟随系统主题与强调色 ——
/// 同一套图标在浅色任务栏上发灰、在深色任务栏上发白。
/// 现在两态**同形**，只靠颜色区分：空闲 = 中性文本色，接管 = 系统强调色。
/// 静态 <c>tray*.ico</c> 只是渲染失败时的回退。</para>
///
/// <para><b>栅格化方式</b>：部件按 <see cref="TrayIconShape" /> 的顺序逐个画成白色蒙版
/// （GDI+ 抗锯齿），再按「填充 = 覆盖合成、擦除 = 透明合成」并进一张 alpha 缓冲 ——
/// 顺序敏感（主屏周围的负空间必须在主屏填充**之前**擦），所以不能把所有形状一次画完。</para>
///
/// <para><b>GDI 纪律</b>（docs/design/28）：<b>不用 <c>Icon.FromHandle(bitmap.GetHicon())</c></b>——
/// 那条路会留下一个没人销毁的图标句柄。改为把像素读出来、在内存里拼一个 DIB 帧的 .ico，
/// 全程不产生需要手动销毁的 GDI 句柄；Bitmap / Graphics / Pen / Brush 用完即释放。</para>
/// </summary>
public static class TrayIconRenderer
{
    /// <summary>默认帧尺寸（16 是 100% 缩放下的托盘尺寸；20/24/32 给 125%/150%/200%）。</summary>
    private static readonly int[] DefaultSizes = [16, 20, 24, 32];

    /// <summary>
    /// 渲染一个单色图标。
    /// </summary>
    /// <param name="color">图标颜色。</param>
    /// <param name="sizes">帧尺寸。</param>
    /// <returns>图标；渲染失败返回 null（调用方回退到静态 .ico）。</returns>
    public static Icon? Render(ThemeColor color, int[]? sizes = null)
        => RenderIco(color, sizes) is { } bytes ? new Icon(new MemoryStream(bytes)) : null;

    /// <summary>
    /// 渲染成 .ico 字节（静态回退图标 <c>tray*.ico</c> 也走这条路：
    /// 回退图标与运行时图标必须同形，见 <c>tools/gen-tray-icon.ps1</c>）。
    /// </summary>
    /// <param name="color">图标颜色。</param>
    /// <param name="sizes">帧尺寸。</param>
    /// <returns>.ico 字节；渲染失败返回 null。</returns>
    public static byte[]? RenderIco(ThemeColor color, int[]? sizes = null)
    {
        try
        {
            var frames = new List<byte[]>();
            foreach (var size in sizes ?? DefaultSizes)
            {
                var frame = RenderFrame(size, color);
                if (frame is not null)
                {
                    frames.Add(frame);
                }
            }

            if (frames.Count == 0)
            {
                return null;
            }

            return BuildIco(frames, sizes ?? DefaultSizes);
        }
        catch (Exception)
        {
            // 图标只是锦上添花：失败就回退，绝不带崩托盘。
            return null;
        }
    }

    private static byte[]? RenderFrame(int size, ThemeColor color)
    {
        var parts = TrayIconShape.Build(size);

        // alpha 缓冲：整张图只有一个颜色，透明度就是形状的覆盖度。
        var alpha = new byte[size * size];
        foreach (var part in parts)
        {
            using var mask = RenderMask(part, size);
            if (mask is null)
            {
                return null;
            }

            Combine(alpha, size, mask, part.Kind);
        }

        // 读 alpha → DIB（BGRA，自下而上）+ 全 0 的 AND 掩码（我们用 alpha 表达透明）。
        var maskRow = ((size + 31) / 32) * 4;
        var frame = new byte[40 + (size * size * 4) + (maskRow * size)];
        var header = frame.AsSpan(0, 40);
        WriteInt32(header, 0, 40);          // biSize
        WriteInt32(header, 4, size);        // biWidth
        WriteInt32(header, 8, size * 2);    // biHeight（XOR + AND）
        header[12] = 1;                     // biPlanes
        header[14] = 32;                    // biBitCount

        var xor = frame.AsSpan(40, size * size * 4);
        for (var row = 0; row < size; row++)
        {
            var sourceRow = size - 1 - row; // DIB 自下而上
            for (var x = 0; x < size; x++)
            {
                var pixel = xor.Slice((row * size * 4) + (x * 4), 4);
                pixel[0] = color.B;
                pixel[1] = color.G;
                pixel[2] = color.R;
                pixel[3] = alpha[(sourceRow * size) + x];
            }
        }

        return frame;
    }

    /// <summary>把一个部件画成白色蒙版（返回位图的 alpha = 覆盖度；调用方负责释放）。</summary>
    private static Bitmap? RenderMask(TrayIconPart part, int size)
    {
        try
        {
            var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bitmap);
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var points = new PointF[part.Points.Count];
            for (var i = 0; i < part.Points.Count; i++)
            {
                points[i] = new PointF((float)part.Points[i].X, (float)part.Points[i].Y);
            }

            using var brush = new SolidBrush(Color.White);
            if (part.Closed)
            {
                using var path = new GraphicsPath();
                path.AddPolygon(points);
                g.FillPath(brush, path);
            }
            else if (points.Length >= 2)
            {
                using var pen = new Pen(Color.White, (float)part.StrokeWidth)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                    LineJoin = LineJoin.Round,
                };
                g.DrawLines(pen, points);
            }

            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>把蒙版并进 alpha 缓冲：填充 = 覆盖合成，擦除 = 透明合成。</summary>
    private static void Combine(byte[] alpha, int size, Bitmap mask, TrayIconPartKind kind)
    {
        var rect = new Rectangle(0, 0, size, size);
        var data = mask.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var stride = data.Stride;
            var pixels = new byte[stride * size];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);

            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var coverage = pixels[(y * stride) + (x * 4) + 3];
                    var index = (y * size) + x;
                    alpha[index] = kind == TrayIconPartKind.Fill
                        ? (byte)Math.Min(255, alpha[index] + (((255 - alpha[index]) * coverage + 127) / 255))
                        : (byte)(((alpha[index] * (255 - coverage)) + 127) / 255);
                }
            }
        }
        finally
        {
            mask.UnlockBits(data);
        }
    }

    private static byte[] BuildIco(IReadOnlyList<byte[]> frames, IReadOnlyList<int> sizes)
    {
        var headerSize = 6 + (16 * frames.Count);
        var total = headerSize + frames.Sum(f => f.Length);
        var ico = new byte[total];

        ico[0] = 0;
        ico[1] = 0;
        ico[2] = 1; // 类型：图标
        ico[3] = 0;
        ico[4] = (byte)(frames.Count & 0xFF);
        ico[5] = (byte)((frames.Count >> 8) & 0xFF);

        var offset = headerSize;
        for (var i = 0; i < frames.Count; i++)
        {
            var entry = ico.AsSpan(6 + (i * 16), 16);
            var size = sizes[Math.Min(i, sizes.Count - 1)];
            entry[0] = (byte)(size >= 256 ? 0 : size);
            entry[1] = (byte)(size >= 256 ? 0 : size);
            entry[2] = 0; // 调色板数
            entry[3] = 0;
            entry[4] = 1; // 平面数
            entry[5] = 0;
            entry[6] = 32; // 位深
            entry[7] = 0;
            WriteInt32(entry, 8, frames[i].Length);
            WriteInt32(entry, 12, offset);

            frames[i].CopyTo(ico, offset);
            offset += frames[i].Length;
        }

        return ico;
    }

    private static void WriteInt32(Span<byte> target, int offset, int value)
    {
        target[offset] = (byte)(value & 0xFF);
        target[offset + 1] = (byte)((value >> 8) & 0xFF);
        target[offset + 2] = (byte)((value >> 16) & 0xFF);
        target[offset + 3] = (byte)((value >> 24) & 0xFF);
    }
}
