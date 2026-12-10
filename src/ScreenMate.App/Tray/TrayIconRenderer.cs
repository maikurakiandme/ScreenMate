using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using ScreenMate.Core.Themes;

namespace ScreenMate.App.Tray;

/// <summary>
/// 托盘图标渲染器：把 Segoe Fluent Icons 的字形画成**跟随主题 / 强调色**的托盘图标。
///
/// <para><b>为什么不用静态 .ico</b>（docs/design/40 §4.3）：
/// 静态位图不跟随系统主题与强调色 —— 同一套图标在浅色任务栏上发灰、在深色任务栏上发白，
/// 接管态用「另一张图」表达状态，视觉重量差一个量级。
/// 现在两态**同形**，只靠颜色区分：空闲 = 中性文本色，接管 = 系统强调色。</para>
///
/// <para><b>GDI 纪律</b>（docs/design/28）：这里**不用 <c>Icon.FromHandle(bitmap.GetHicon())</c>**——
/// 那条路会留下一个没人销毁的图标句柄。改为把像素读出来、在内存里拼一个 DIB 帧的 .ico，
/// 全程不产生需要手动销毁的 GDI 句柄；Bitmap / Font / Graphics 用完即释放。</para>
/// </summary>
public static class TrayIconRenderer
{
    /// <summary>托盘图标用的字形：Segoe Fluent Icons 的 Monitor（E7F4），已渲染验证。</summary>
    public const string MonitorGlyph = "\uE7F4";

    /// <summary>默认帧尺寸（16 是 100% 缩放下的托盘尺寸；24/32 给 150%/200%）。</summary>
    private static readonly int[] DefaultSizes = [16, 20, 24, 32];

    /// <summary>
    /// 渲染一个单色图标。
    /// </summary>
    /// <param name="color">字形颜色。</param>
    /// <param name="glyph">字形（默认 Monitor）。</param>
    /// <param name="sizes">帧尺寸。</param>
    /// <returns>图标；渲染失败返回 null（调用方回退到静态 .ico）。</returns>
    public static Icon? Render(ThemeColor color, string glyph = MonitorGlyph, int[]? sizes = null)
    {
        try
        {
            var frames = new List<byte[]>();
            foreach (var size in sizes ?? DefaultSizes)
            {
                var frame = RenderFrame(size, color, glyph);
                if (frame is not null)
                {
                    frames.Add(frame);
                }
            }

            if (frames.Count == 0)
            {
                return null;
            }

            return new Icon(new MemoryStream(BuildIco(frames, sizes ?? DefaultSizes)));
        }
        catch (Exception)
        {
            // 图标只是锦上添花：失败就回退，绝不带崩托盘。
            return null;
        }
    }

    private static byte[]? RenderFrame(int size, ThemeColor color, string glyph)
    {
        using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            using var font = CreateIconFont(size);
            if (font is null)
            {
                return null;
            }

            using var brush = new SolidBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
            var format = StringFormat.GenericTypographic;
            var measured = g.MeasureString(glyph, font, PointF.Empty, format);
            var x = (size - measured.Width) / 2f;
            var y = (size - measured.Height) / 2f;
            g.DrawString(glyph, font, brush, x, y, format);
        }

        // 读像素 → DIB（BGRA，自下而上）+ 全 0 的 AND 掩码（我们用 alpha 表达透明）。
        var data = bitmap.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var stride = data.Stride;
            var pixels = new byte[stride * size];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);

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
                pixels.AsSpan(sourceRow * stride, size * 4).CopyTo(xor.Slice(row * size * 4, size * 4));
            }

            return frame;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static Font? CreateIconFont(int size)
    {
        foreach (var family in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
        {
            try
            {
                return new Font(family, size * 0.92f, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            catch (ArgumentException)
            {
                // 字体不存在 → 试下一个。
            }
        }

        return null;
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
