using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Tests;

/// <summary>
/// 接缝裁剪变体的位图处理（docs/design/21-seam-clipped-cursor.md）。
///
/// - 裁剪：把位图在接缝侧裁透明 → 硬件光标平面无内容可画，碎片物理上不存在；
/// - 深度是**含端点**的（热点出发 0..n 偏移内的像素保留），-1 = 该方向不裁。
/// </summary>
public class CursorBitmapOpsTests
{
    /// <summary>造一张 4×4 的位图：每个像素不透明，颜色按坐标递增（便于验证插值）。</summary>
    private static byte[] MakeRamp(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var index = (y * width + x) * 4;
                pixels[index] = (byte)(x * 10);         // B
                pixels[index + 1] = (byte)(y * 10);     // G
                pixels[index + 2] = 128;                // R
                pixels[index + 3] = 255;                // A
            }
        }

        return pixels;
    }


    // ── 接缝裁剪（docs/design/21）：把位图在接缝侧裁透明 ───────────────────

    private static byte[] AlphaAt(byte[] pixels, int width, int x, int y)
    {
        var i = ((y * width) + x) * 4;
        return pixels[i..(i + 4)];
    }

    [Fact]
    public void 右侧裁剪只保留热点出发的指定深度()
    {
        var source = MakeRamp(8, 8); // 热点 (3,3)，全不透明
        var depth = new CursorClipDepth(Right: 2, Left: -1, Top: -1, Bottom: -1);

        var ok = CursorBitmapOps.TryClipExtent(source, 8, 8, 3, 3, depth, out var clipped);

        Assert.True(ok);

        // 保留 dx ≤ 2（x ≤ 5）；x=6,7 被清透明。
        Assert.Equal(255, AlphaAt(clipped, 8, 5, 3)[3]);
        Assert.Equal(0, AlphaAt(clipped, 8, 6, 3)[3]);
        Assert.Equal(0, AlphaAt(clipped, 8, 7, 3)[3]);

        // 其它行同列也清了；左侧不受影响。
        Assert.Equal(0, AlphaAt(clipped, 8, 6, 0)[3]);
        Assert.Equal(255, AlphaAt(clipped, 8, 0, 3)[3]);
    }

    [Fact]
    public void 深度为0时只剩热点一列()
    {
        var source = MakeRamp(8, 8);
        var depth = new CursorClipDepth(Right: 0, Left: -1, Top: -1, Bottom: -1);

        CursorBitmapOps.TryClipExtent(source, 8, 8, 3, 3, depth, out var clipped);

        Assert.Equal(255, AlphaAt(clipped, 8, 3, 3)[3]);
        Assert.Equal(0, AlphaAt(clipped, 8, 4, 3)[3]);
        Assert.Equal(255, AlphaAt(clipped, 8, 2, 3)[3]); // 左侧未裁 → 仍不透明
    }

    [Fact]
    public void 上下左右四个方向都能裁()
    {
        var source = MakeRamp(8, 8);
        var depth = new CursorClipDepth(Right: 1, Left: 1, Top: 1, Bottom: 1);

        CursorBitmapOps.TryClipExtent(source, 8, 8, 3, 3, depth, out var clipped);

        // 保留 [2..4]×[2..4]；其余清透明。
        Assert.Equal(255, AlphaAt(clipped, 8, 4, 4)[3]);
        Assert.Equal(0, AlphaAt(clipped, 8, 5, 4)[3]);
        Assert.Equal(0, AlphaAt(clipped, 8, 4, 5)[3]);
        Assert.Equal(0, AlphaAt(clipped, 8, 1, 4)[3]);
        Assert.Equal(0, AlphaAt(clipped, 8, 4, 1)[3]);
    }

    [Fact]
    public void 清透明时连预乘后的颜色一起清零()
    {
        var source = MakeRamp(8, 8);
        var depth = new CursorClipDepth(Right: 0, Left: -1, Top: -1, Bottom: -1);

        CursorBitmapOps.TryClipExtent(source, 8, 8, 3, 3, depth, out var clipped);

        // 预乘格式下 RGB 必须一起清零，否则半透明边缘会晕出颜色。
        var pixel = AlphaAt(clipped, 8, 7, 3);
        Assert.Equal(0, pixel[0]);
        Assert.Equal(0, pixel[1]);
        Assert.Equal(0, pixel[2]);
        Assert.Equal(0, pixel[3]);
    }

    [Fact]
    public void 不裁剪时原样返回()
    {
        var source = MakeRamp(8, 8);

        var ok = CursorBitmapOps.TryClipExtent(
            source, 8, 8, 3, 3, CursorClipDepth.None, out var clipped);

        Assert.True(ok);
        Assert.Same(source, clipped);
    }
}
