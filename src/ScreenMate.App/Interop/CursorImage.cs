namespace ScreenMate.App.Interop;

/// <summary>
/// 一张光标位图（物理像素）。
///
/// 数据是**预乘 alpha 的 BGRA**、自上而下排列 —— 正好是 <c>UpdateLayeredWindow</c>（ULW_ALPHA）
/// 要求的格式，不用再做转换。
/// </summary>
public sealed class CursorImage
{
    public CursorImage(int width, int height, int hotspotX, int hotspotY, byte[] pixels)
    {
        Width = width;
        Height = height;
        HotspotX = hotspotX;
        HotspotY = hotspotY;
        Pixels = pixels;
    }

    /// <summary>位图宽（物理像素）。</summary>
    public int Width { get; }

    /// <summary>位图高（物理像素）。</summary>
    public int Height { get; }

    /// <summary>热点在位图中的 x（从左起）。</summary>
    public int HotspotX { get; }

    /// <summary>热点在位图中的 y（从上起）。</summary>
    public int HotspotY { get; }

    /// <summary>预乘 alpha 的 BGRA 像素（每像素 4 字节，自上而下）。</summary>
    public byte[] Pixels { get; }

    /// <summary>墨迹相对热点的向左最大距离（物理像素）。</summary>
    public int InkLeft { get; init; }

    /// <summary>墨迹相对热点的向右最大距离（物理像素）。</summary>
    public int InkRight { get; init; }

    /// <summary>墨迹相对热点的向上最大距离（物理像素）。</summary>
    public int InkUp { get; init; }

    /// <summary>墨迹相对热点的向下最大距离（物理像素）。</summary>
    public int InkDown { get; init; }
}
