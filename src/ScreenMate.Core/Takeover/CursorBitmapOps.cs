using ScreenMate.Core.Display;

namespace ScreenMate.Core.Takeover;

/// <summary>
/// 光标位图的裁剪（纯逻辑，可单测）。
///
/// 位图格式：**预乘 alpha 的 BGRA、自上而下**（与 <c>GetIconInfo</c>/<c>GetDIBits</c> 的产出一致）。
/// 预乘的好处是清透明时直接把四个通道一起清零，不会晕出颜色。
/// </summary>
public static class CursorBitmapOps
{
    /// <summary>
    /// 把位图裁剪到「热点出发的墨迹范围」内：范围外的像素清成全透明（含预乘后的 RGB）。
    ///
    /// 接缝裁剪模式用它生成「接缝侧已裁透明」的光标变体（docs/design/21）：
    /// 硬件光标平面画的是这张图 → 越界部分无内容可画 → 碎片在物理上不存在。
    /// 深度是**含端点**的（保留热点出发 0..n 偏移内的像素），-1 = 该方向不裁。
    /// </summary>
    public static bool TryClipExtent(
        byte[] source,
        int width,
        int height,
        int hotX,
        int hotY,
        CursorClipDepth depth,
        out byte[] clipped)
    {
        clipped = Array.Empty<byte>();

        if (source is null || source.Length < width * height * 4 || width <= 0 || height <= 0)
        {
            return false;
        }

        if (depth.IsNone)
        {
            clipped = source;
            return true;
        }

        clipped = (byte[])source.Clone();

        for (var y = 0; y < height; y++)
        {
            var dy = y - hotY;
            if ((depth.Top >= 0 && dy < -depth.Top) || (depth.Bottom >= 0 && dy > depth.Bottom))
            {
                ClearRow(clipped, width, y);
                continue;
            }

            for (var x = 0; x < width; x++)
            {
                var dx = x - hotX;
                if ((depth.Right >= 0 && dx > depth.Right) || (depth.Left >= 0 && dx < -depth.Left))
                {
                    var index = ((y * width) + x) * 4;
                    clipped[index] = 0;
                    clipped[index + 1] = 0;
                    clipped[index + 2] = 0;
                    clipped[index + 3] = 0;
                }
            }
        }

        return true;
    }

    private static void ClearRow(byte[] pixels, int width, int y)
    {
        Array.Clear(pixels, y * width * 4, width * 4);
    }

}
