namespace ScreenMate.Core.Takeover;

/// <summary>
/// 光标位图的裁剪深度（相对热点的**含端点**墨迹延伸，物理像素）。
///
/// 每个方向一个值：该方向上，热点出发 <c>0..n</c> 偏移内的像素保留，更远的清成透明。
/// <c>-1</c> = 该方向不裁（原图）。
/// </summary>
public readonly record struct CursorClipDepth(int Right, int Left, int Top, int Bottom)
{
    /// <summary>不裁剪（整张原图）。</summary>
    public static readonly CursorClipDepth None = new(-1, -1, -1, -1);

    /// <summary>是否完全不裁剪。</summary>
    public bool IsNone => Right < 0 && Left < 0 && Top < 0 && Bottom < 0;

    /// <summary>取指定边的深度。</summary>
    public int Get(SeamEdge edge) => edge switch
    {
        SeamEdge.Right => Right,
        SeamEdge.Left => Left,
        SeamEdge.Top => Top,
        SeamEdge.Bottom => Bottom,
        _ => -1,
    };

    /// <summary>返回把指定边设为 <paramref name="depth"/> 后的新值。</summary>
    public CursorClipDepth With(SeamEdge edge, int depth) => edge switch
    {
        SeamEdge.Right => this with { Right = depth },
        SeamEdge.Left => this with { Left = depth },
        SeamEdge.Top => this with { Top = depth },
        SeamEdge.Bottom => this with { Bottom = depth },
        _ => this,
    };
}
