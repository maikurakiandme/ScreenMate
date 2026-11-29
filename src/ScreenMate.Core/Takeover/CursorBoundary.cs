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
    /// 墨迹范围的安全余量（物理像素）：盖住栅格化 / 抗锯齿在位图边缘的 1px 溢出。
    /// </summary>
    public const int InkSafetyMargin = 1;

    /// <summary>
    /// 把**含端点**的墨迹延伸换算到 toDpi（按像素块换算，再加安全余量）。
    ///
    /// 为什么不能用 <see cref="ScaleLength"/>：墨迹值是「热点到最远墨迹像素」的**含端点**距离
    /// （墨迹占 0..n 共 n+1 列），而按比例缩放整数长度会丢掉端点那一列——
    /// 2× 缩放下 12 会被算成 24，但真实墨迹占到第 25 物理列 → 副屏上出现 1~2px 碎片
    /// （异缩放下就是用户看到的「一小条放大的鼠标」）。
    /// 含端点换算：ceil((n+1) × to / from) − 1，再加 <see cref="InkSafetyMargin"/>。
    /// n = 0 = 热点方向上没有墨迹 → 不加余量（没有墨迹边缘，没有可晕开的东西）。
    /// </summary>
    public static int ScaleInkExtent(int extent, int fromDpi, int toDpi)
    {
        if (extent <= 0)
        {
            return 0;
        }

        var scaled = extent;
        if (fromDpi > 0 && toDpi > 0 && fromDpi != toDpi)
        {
            scaled = (int)Math.Ceiling((extent + 1) * (double)toDpi / fromDpi) - 1;
        }

        return scaled + InkSafetyMargin;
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
        return ComputeInsetRect(primary, others, GetInk(metrics, primaryDpi));
    }

    /// <summary>
    /// 按给定墨迹（物理像素、含端点）内缩的裁剪矩形。
    /// 接缝裁剪模式用它把「正在绘制的墨迹」（含替换传播窗口）直接变成位置兜底内缩。
    /// </summary>
    public static ScreenRect ComputeInsetRect(
        ScreenRect primary,
        IReadOnlyList<MonitorBounds>? others,
        Ink ink)
    {
        if (primary.IsEmpty)
        {
            return primary;
        }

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

        var spills = ComputeSpillRects(primary, ink);
        var rightSpill = spills.Right;
        var leftSpill = spills.Left;
        var bottomSpill = spills.Bottom;
        var topSpill = spills.Top;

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
    public readonly record struct Ink(int Left, int Right, int Up, int Down);

    /// <summary>
    /// 取墨迹范围（物理像素、**含端点**、带安全余量）：优先用度量里的墨迹信息；
    /// 没有就退回位图框（保守，宁可热区宽一点也不漏）。
    /// </summary>
    public static Ink GetInk(CursorMetrics metrics, int primaryDpi)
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
            ScaleInkExtent(left, metrics.Dpi, primaryDpi),
            ScaleInkExtent(right, metrics.Dpi, primaryDpi),
            ScaleInkExtent(up, metrics.Dpi, primaryDpi),
            ScaleInkExtent(down, metrics.Dpi, primaryDpi));
    }

    /// <summary>
    /// 找出主屏的哪几条边与其它显示器相邻（光标越过那条边就会画到旁边的屏上）。
    ///
    /// 判定方式与保守模式的内缩一致：看「光标墨迹的最坏溢出矩形」是否碰到别的显示器。
    /// </summary>
    public static IReadOnlyList<SeamEdge> FindAdjacentEdges(
        ScreenRect primary,
        IReadOnlyList<MonitorBounds>? others,
        CursorMetrics metrics,
        int primaryDpi)
    {
        var edges = new List<SeamEdge>();
        if (primary.IsEmpty)
        {
            return edges;
        }

        var ink = GetInk(metrics, primaryDpi);
        if (ink.Right <= 0 && ink.Left <= 0 && ink.Down <= 0 && ink.Up <= 0)
        {
            return edges;
        }

        var spills = ComputeSpillRects(primary, ink);
        foreach (var other in others ?? Array.Empty<MonitorBounds>())
        {
            var rect = other.Rect;
            if (rect.IsEmpty)
            {
                continue;
            }

            AddIf(spills.Right.IntersectsWith(rect), SeamEdge.Right, edges);
            AddIf(spills.Left.IntersectsWith(rect), SeamEdge.Left, edges);
            AddIf(spills.Bottom.IntersectsWith(rect), SeamEdge.Bottom, edges);
            AddIf(spills.Top.IntersectsWith(rect), SeamEdge.Top, edges);
        }

        return edges;
    }

    private static void AddIf(bool condition, SeamEdge edge, List<SeamEdge> edges)
    {
        if (condition && !edges.Contains(edge))
        {
            edges.Add(edge);
        }
    }

    /// <summary>
    /// 光标墨迹溢出到四条边的矩形（热点可能出现在主屏任意位置时的最坏情况）。
    /// 竖直范围 = 热点可能出现的范围 ± 墨迹的竖直延伸；水平范围同理
    /// （否则「副屏斜着摆在角落」这种情形会漏判）。
    /// </summary>
    public static (ScreenRect Right, ScreenRect Left, ScreenRect Bottom, ScreenRect Top) ComputeSpillRects(ScreenRect primary, Ink ink)
    {
        var vertical = primary.Height + ink.Up + ink.Down;
        var horizontal = primary.Width + ink.Left + ink.Right;

        var rightSpill = new ScreenRect(primary.Right, primary.Y - ink.Up, ink.Right, vertical);
        var leftSpill = new ScreenRect(primary.X - ink.Left, primary.Y - ink.Up, ink.Left, vertical);
        var bottomSpill = new ScreenRect(primary.X - ink.Left, primary.Bottom, horizontal, ink.Down);
        var topSpill = new ScreenRect(primary.X - ink.Left, primary.Y - ink.Up, horizontal, ink.Up);
        return (rightSpill, leftSpill, bottomSpill, topSpill);
    }

}
