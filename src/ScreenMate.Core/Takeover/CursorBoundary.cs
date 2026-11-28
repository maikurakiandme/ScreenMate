using ScreenMate.Core.Display;

namespace ScreenMate.Core.Takeover;

/// <summary>
/// 光标边界的几何计算。
///
/// 背景（docs/design/14-cursor-boundary-and-layout-fix.md）：
/// <c>ClipCursor</c> 只约束光标**热点位置**，不约束**位图绘制范围**。
/// 热点贴到主屏右缘时，光标图像会画到右边的显示器上 —— 用户看到「副屏左缘一块光标碎片」。
///
/// 这里有一个**绕不开的取舍**（第一性原理）：
/// - 想要「热点精确到屏幕边缘」（像单屏一样）→ 裁剪矩形必须是主屏完整矩形，
///   代价是光标图像会有一小截画到旁边的显示器上；
/// - 想要「图像绝不越界」→ 裁剪矩形必须在相邻边上内缩（按墨迹范围），
///   代价是那一条边的最后一个光标宽度够不到。
///
/// 为什么不能两全（v1.3.1 调研结论）：
/// 系统光标的**形状与显隐属于「鼠标下方那个窗口所在的线程」**，
/// 托盘程序既不能改它的形状（<c>SetCursor</c> 只作用于调用线程），
/// 也不能把它藏起来（<c>ShowCursor</c> 的计数器是线程私有的）——
/// 所以「自己接管光标绘制、顺便把系统光标藏掉」这条路是走不通的。
/// 详见 docs/design/14-cursor-boundary-and-layout-fix.md。
///
/// 因此本类只提供「保守模式」需要的内缩计算：
/// 内缩量取**光标墨迹**相对热点的距离（不是整个位图框），
/// 所以间隙是「刚好不越界」的最小值（例如 200% 缩放下 24px，而不是 64px）。
/// </summary>
public static class CursorBoundary
{
    /// <summary>默认 DPI（96 = 100% 缩放）。</summary>
    public const int DefaultDpi = 96;

    /// <summary>把在 fromDpi 下测得的长度换算到 toDpi（向上取整，宁可多留也不漏）。</summary>
    public static int ScaleLength(int length, int fromDpi, int toDpi)
    {
        if (length <= 0)
        {
            return 0;
        }

        if (fromDpi <= 0 || toDpi <= 0 || fromDpi == toDpi)
        {
            return length;
        }

        return (int)Math.Ceiling(length * (double)toDpi / fromDpi);
    }

    /// <summary>
    /// 保守模式下的裁剪矩形：在与其它显示器相邻的边上，按**光标墨迹范围**内缩。
    ///
    /// 内缩量取墨迹而不是位图框：位图框里大部分是留白，
    /// 按框内缩会让间隙变成「整整一个光标宽」（200% 缩放下 64px），手感像坏了一样；
    /// 按墨迹内缩则刚好够用（例如 24px）。
    ///
    /// 拿不到墨迹信息时退回位图框（保守，宁可留白大一点也不能漏）。
    /// </summary>
    public static ScreenRect ComputeInsetRect(
        ScreenRect primary,
        IReadOnlyList<MonitorBounds>? others,
        CursorMetrics metrics,
        int primaryDpi)
    {
        if (primary.IsEmpty)
        {
            return primary;
        }

        var ink = ResolveInk(metrics, primaryDpi);

        // 每个方向各用各的墨迹：箭头只有右下方有墨迹，左上方本来就不会越界。
        var right = ink.Right;
        var left = ink.Left;
        var down = ink.Down;
        var up = ink.Up;

        if (right <= 0 && left <= 0 && down <= 0 && up <= 0)
        {
            return primary;
        }

        var rectLeft = primary.X;
        var rectTop = primary.Y;
        var rectRight = primary.Right;
        var rectBottom = primary.Bottom;

        // 光标在最坏情况（热点贴着角落）下的四个溢出区。
        // 竖直范围 = 热点可能出现的范围 ± 墨迹的竖直延伸；
        // 水平范围同理（否则「副屏斜着摆在角落」这种情形会漏判）。
        var vertical = primary.Height + up + down;
        var horizontal = primary.Width + left + right;

        var rightSpill = new ScreenRect(primary.Right, primary.Y - up, right, vertical);
        var leftSpill = new ScreenRect(primary.X - left, primary.Y - up, left, vertical);
        var bottomSpill = new ScreenRect(primary.X - left, primary.Bottom, horizontal, down);
        var topSpill = new ScreenRect(primary.X - left, primary.Y - up, horizontal, up);

        foreach (var other in others ?? Array.Empty<MonitorBounds>())
        {
            var rect = other.Rect;
            if (rect.IsEmpty)
            {
                continue;
            }

            if (rightSpill.IntersectsWith(rect))
            {
                rectRight = Math.Min(rectRight, primary.Right - right);
            }

            if (leftSpill.IntersectsWith(rect))
            {
                rectLeft = Math.Max(rectLeft, primary.X + left);
            }

            if (bottomSpill.IntersectsWith(rect))
            {
                rectBottom = Math.Min(rectBottom, primary.Bottom - down);
            }

            if (topSpill.IntersectsWith(rect))
            {
                rectTop = Math.Max(rectTop, primary.Y + up);
            }
        }

        return new ScreenRect(rectLeft, rectTop, rectRight - rectLeft, rectBottom - rectTop);
    }

    /// <summary>墨迹范围（相对热点，按主屏 DPI 换算后的物理像素）。</summary>
    private readonly record struct Ink(int Left, int Right, int Up, int Down);

    /// <summary>
    /// 取墨迹范围：优先用度量里的墨迹信息；没有就退回位图框（保守，宁可热区宽一点也不漏）。
    /// </summary>
    private static Ink ResolveInk(CursorMetrics metrics, int primaryDpi)
    {
        var left = metrics.InkLeft;
        var right = metrics.InkRight;
        var up = metrics.InkUp;
        var down = metrics.InkDown;

        if (left <= 0 && right <= 0 && up <= 0 && down <= 0)
        {
            left = metrics.HotspotX;
            right = Math.Max(0, metrics.Width - metrics.HotspotX);
            up = metrics.HotspotY;
            down = Math.Max(0, metrics.Height - metrics.HotspotY);
        }

        return new Ink(
            ScaleLength(left, metrics.Dpi, primaryDpi),
            ScaleLength(right, metrics.Dpi, primaryDpi),
            ScaleLength(up, metrics.Dpi, primaryDpi),
            ScaleLength(down, metrics.Dpi, primaryDpi));
    }
}
