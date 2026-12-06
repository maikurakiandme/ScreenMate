namespace ScreenMate.Core.Display;

/// <summary>接缝在主屏的哪一侧（空洞插在哪条边上）。</summary>
public enum SeamSide
{
    /// <summary>不构成接缝（斜着摆 / 不重叠 / 完全分离）。</summary>
    None = 0,

    Left,
    Right,
    Top,
    Bottom,
}

/// <summary>参与空洞计算的一块显示器（Win32 设备名 + 桌面矩形）。</summary>
/// <param name="Id">Win32 设备名（如 \\.\DISPLAY2），稳定标识一块屏。</param>
/// <param name="Rect">该屏在虚拟桌面上的矩形（物理像素，Win32 坐标系）。</param>
public sealed record SeamGapMonitor(string Id, ScreenRect Rect);

/// <summary>一条接缝的现状与判定。</summary>
/// <param name="DeviceId">接缝另一侧那块屏的 id。</param>
/// <param name="Side">接缝在主屏的哪一侧。</param>
/// <param name="Gap">两块屏之间**当前**的空洞宽度（物理像素）；0 = 紧贴。</param>
/// <param name="Overlap">交接带内的重叠长度（物理像素）；0 = 两块屏在另一轴上不重叠（光标不可能跨过去）。</param>
/// <param name="NeedsGap">是否需要插入空洞（紧贴且有重叠）。</param>
public sealed record SeamState(
    string DeviceId,
    SeamSide Side,
    int Gap,
    int Overlap,
    bool NeedsGap);

/// <summary>一次显示器挪动（空洞就是这样造出来的：把副屏在虚拟桌面上挪开一段）。</summary>
/// <param name="DeviceId">被挪动的屏。</param>
/// <param name="From">挪之前的桌面矩形。</param>
/// <param name="To">挪之后的桌面矩形。</param>
public sealed record DisplayMove(string DeviceId, ScreenRect From, ScreenRect To);

/// <summary>空洞计划（纯逻辑产出，Win32 层只负责执行）。</summary>
public sealed record SeamGapPlan(IReadOnlyList<SeamState> Seams, IReadOnlyList<DisplayMove> Moves)
{
    /// <summary>是否需要执行挪动。</summary>
    public bool HasMoves => Moves.Count > 0;

    /// <summary>每一条有效接缝都已有空洞（>0）。</summary>
    public bool IsGapInPlace => Seams.Count > 0 && Seams.All(s => s.Gap > 0);

    /// <summary>空洞宽度是否都达到期望值。</summary>
    public bool MeetsWidth(int gapWidth) => Seams.Count > 0 && Seams.All(s => s.Gap >= gapWidth);
}

/// <summary>
/// 虚拟接缝（空洞）计划器：**纯逻辑**，只算几何，不碰 Win32。
///
/// <para><b>要解决的问题</b>（docs/design/34）：光标碎片是硬件光标平面**跨输出不裁剪**造成的
/// （MPO 开启时）。应用层能做的只有「不让热点靠近接缝」（死区）或「裁系统光标位图」
/// （应用一 <c>SetCursor</c> 就失效）。真正的根治是让碎片**落在没有屏幕的地方**。</para>
///
/// <para><b>机制</b>：虚拟桌面是所有显示器矩形的并集；**不属于任何矩形的那块区域不会被任何屏幕渲染**。
/// 把副屏的桌面矩形沿接缝方向挪开 G 像素，主屏与副屏之间就出现一条「空洞」——
/// 光标越过主屏右缘时，碎片正好落进空洞，谁也看不见，副屏左缘干净，
/// 而主屏的最后一列完全可达（不需要任何位置内缩 → 没有死区）。</para>
///
/// <para><b>为什么挪副屏而不是挪主屏</b>：空洞必须落在**所有显示器矩形之外**。
/// 挪主屏的话，空洞会落进主屏自己的矩形里 → 照样被渲染出来 → 白挪。
/// 所以永远把「光标不该出现的那块屏」（接管模式下是副屏）挪开。</para>
///
/// <para><b>不碰用户已有的布局</b>：只有「紧贴（gap = 0）」的接缝才会被撑开；
/// 用户自己留的间隙（gap &gt; 0）一律不动。</para>
/// </summary>
public static class SeamGapPlanner
{
    /// <summary>
    /// 默认空洞宽度（物理像素）。
    ///
    /// 依据：主屏 200% 时标准箭头的墨迹向右约 22 物理像素、⇔ 缩放光标可达 44+。
    /// 48 能盖住标准箭头与绝大多数自定义光标；更大的形状由「额外内缩」兜底
    /// （墨迹超出空洞宽度时才收紧位置，不会漏）。
    /// </summary>
    public const int DefaultGapWidth = 48;

    /// <summary>
    /// 算出「把紧贴的接缝撑开成 <paramref name="gapWidth"/>」要挪哪些屏。
    ///
    /// 只有 gap = 0（紧贴）且两块屏在另一轴上有重叠的接缝才会被处理；
    /// 斜着摆（不重叠）不构成接缝 → 光标根本跨不过去 → 不需要空洞。
    /// </summary>
    public static SeamGapPlan PlanOpenGap(
        ScreenRect primary,
        IReadOnlyList<SeamGapMonitor> others,
        int gapWidth = DefaultGapWidth)
    {
        return Plan(primary, others, gapWidth, onlyWhenAdjacent: true);
    }

    /// <summary>
    /// 算出「把已有空洞的接缝合回去（贴紧）」要挪哪些屏。
    /// 与 <see cref="PlanOpenGap"/> 互为逆操作，用于「恢复原布局」。
    /// </summary>
    public static SeamGapPlan PlanCloseGap(
        ScreenRect primary,
        IReadOnlyList<SeamGapMonitor> others)
    {
        return Plan(primary, others, 0, onlyWhenAdjacent: false);
    }

    private static SeamGapPlan Plan(
        ScreenRect primary,
        IReadOnlyList<SeamGapMonitor> others,
        int gapWidth,
        bool onlyWhenAdjacent)
    {
        var seams = new List<SeamState>();
        var moves = new List<DisplayMove>();
        var moved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var other in others)
        {
            if (other.Rect.IsEmpty)
            {
                continue;
            }

            var (side, distance, overlap) = Classify(primary, other.Rect);
            if (side == SeamSide.None || overlap <= 0)
            {
                // 不构成接缝（斜着摆 / 分离）→ 光标不可能跨过去 → 不需要空洞。
                continue;
            }

            var shouldMove = onlyWhenAdjacent
                ? distance == 0
                : distance > 0;

            seams.Add(new SeamState(other.Id, side, distance, overlap, shouldMove));

            if (!shouldMove)
            {
                continue;
            }

            var delta = Delta(side, gapWidth - distance);

            // 与这块屏「同向且排在它后面」的显示器一起挪，保持用户的相对布局不变。
            foreach (var member in others)
            {
                if (member.Rect.IsEmpty || moved.Contains(member.Id))
                {
                    continue;
                }

                var isReference = string.Equals(member.Id, other.Id, StringComparison.OrdinalIgnoreCase);
                if (!isReference && !IsBeyond(member.Rect, other.Rect, side))
                {
                    continue;
                }

                moves.Add(new DisplayMove(member.Id, member.Rect, member.Rect.Moved(delta.X, delta.Y)));
                moved.Add(member.Id);
            }
        }

        return new SeamGapPlan(seams, moves);
    }

    /// <summary>
    /// 两块屏的相对方位：分离轴、分离距离、另一轴上的重叠长度。
    ///
    /// 分离轴的判定顺序固定（先横后竖）：一块屏只可能在一个方向上与主屏分离。
    /// 斜着摆（右 + 下）会命中「右」，但纵向重叠为 0 → 上层判定为「不构成接缝」✓。
    /// </summary>
    public static (SeamSide Side, int Distance, int Overlap) Classify(ScreenRect primary, ScreenRect other)
    {
        if (other.X >= primary.Right)
        {
            return (SeamSide.Right, other.X - primary.Right, OverlapY(primary, other));
        }

        if (other.Right <= primary.X)
        {
            return (SeamSide.Left, primary.X - other.Right, OverlapY(primary, other));
        }

        if (other.Y >= primary.Bottom)
        {
            return (SeamSide.Bottom, other.Y - primary.Bottom, OverlapX(primary, other));
        }

        if (other.Bottom <= primary.Y)
        {
            return (SeamSide.Top, primary.Y - other.Bottom, OverlapX(primary, other));
        }

        return (SeamSide.None, 0, 0);
    }

    private static int OverlapY(ScreenRect a, ScreenRect b)
        => Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y));

    private static int OverlapX(ScreenRect a, ScreenRect b)
        => Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X));

    /// <summary>沿接缝方向离开主屏的位移（正数 = 远离主屏）。</summary>
    private static (int X, int Y) Delta(SeamSide side, int distance) => side switch
    {
        SeamSide.Right => (distance, 0),
        SeamSide.Left => (-distance, 0),
        SeamSide.Bottom => (0, distance),
        SeamSide.Top => (0, -distance),
        _ => (0, 0),
    };

    /// <summary>某块屏是否排在 <paramref name="reference"/> 的外侧（同一侧、更远）。</summary>
    private static bool IsBeyond(ScreenRect candidate, ScreenRect reference, SeamSide side) => side switch
    {
        SeamSide.Right => candidate.X >= reference.Right,
        SeamSide.Left => candidate.Right <= reference.X,
        SeamSide.Bottom => candidate.Y >= reference.Bottom,
        SeamSide.Top => candidate.Bottom <= reference.Y,
        _ => false,
    };
}
