namespace ScreenMate.Core.Display;

/// <summary>把副屏挪到「无接缝」位置的方案类型。</summary>
public enum SeamFreeKind
{
    /// <summary>副屏已经不与主屏共享任何一条边 → 不需要挪。</summary>
    AlreadyFree = 0,

    /// <summary>挪到主屏正上方（副屏底边贴主屏顶边，只在一个角相接）。</summary>
    Above,

    /// <summary>挪到主屏正下方（副屏顶边贴主屏底边，只在一个角相接）。</summary>
    Below,

    /// <summary>
    /// <b>无法消除</b>：副屏在主屏正上 / 正下方且横向有重叠 → 只挪纵向消不掉共享的横边
    /// （实测横向位置被 Windows 当派生量忽略，改不动）。
    /// 调用方应回退到现有接缝防护（位图裁剪 + 位置内缩）。
    /// </summary>
    CannotFix,
}

/// <summary>
/// 一次「消除接缝」的挪动方案。
/// </summary>
/// <param name="DeviceId">被挪动的屏（副屏）。</param>
/// <param name="From">挪之前的桌面矩形。</param>
/// <param name="To">挪之后**请求**的桌面矩形。</param>
/// <param name="Kind">方案类型。</param>
public sealed record SeamFreePlan(
    string DeviceId,
    ScreenRect From,
    ScreenRect To,
    SeamFreeKind Kind)
{
    /// <summary>是否真的需要挪。</summary>
    public bool NeedsMove => Kind is SeamFreeKind.Above or SeamFreeKind.Below;

    /// <summary>纵向位移（正数 = 往下）。</summary>
    public int DeltaY => To.Y - From.Y;
}

/// <summary>
/// 无接缝布局计划器：**纯逻辑**，只算几何，不碰 Win32。
///
/// <para><b>要解决的问题</b>（docs/design/37）：硬件光标平面按**输出矩形**画，
/// 主屏贴边时越过接缝的那截墨迹会被**另一个输出**画出来（副屏左缘「放大的鼠标」）。
/// 应用层只有两个杠杆：钳住热点（→ 死区）或裁系统光标位图（→ 应用一 <c>SetCursor</c> 就失效）。
/// 两者都把控制权交给了应用，所以「游戏用自己的私有光标」这一格永远是死区
/// （文明 6 实测 48 物理像素）。</para>
///
/// <para><b>第三条路</b>：碎片只可能落在**别的显示器矩形里**。
/// 接管模式下副屏只显示我们的仪表盘，它在虚拟桌面上的**位置没人看得见** →
/// 把副屏挪到主屏**不共享任何一条边**的位置，主屏四条边的外侧就**不属于任何显示器** →
/// 越界的墨迹没有屏幕可画 → 碎片在物理上不存在，同时**不需要任何位置内缩**（死区为零）。
/// 这个结论**与应用是否接管鼠标、用什么光标完全无关**。</para>
///
/// <para><b>为什么目标是「相接」而不是「留缝」</b>：MSDN 明写
/// <i>GDI does not allow any gaps between source surfaces</i> → Windows 会把缝吸掉。
/// 2026-12-07 真机实测：请求 <c>y = -1144</c>（留 64px 净空），系统落到 <c>y = -1080</c>
/// = 副屏底边贴住主屏顶边。所以计划器直接算**相接**位置（Windows 不会改它），
/// 只在主屏的一个角上留下「角对角相接」的残留（见 <see cref="ResidualCorner"/>）。</para>
///
/// <para><b>为什么默认往上挪</b>：残留角在主屏右上角；往下挪则残留在右下角
/// （任务栏与「显示桌面」按钮都在那边）→ 右上角更不常被点到。</para>
/// </summary>
public static class SeamFreePlanner
{
    /// <summary>
    /// 默认净空（物理像素），只用于诊断与判定「还差多少」。
    ///
    /// 依据：主屏 200% 时标准箭头墨迹约 22 物理像素，⇔ 缩放光标可达 44+，
    /// 文明 6 的私有光标实测 48。
    /// </summary>
    public const int DefaultClearance = 64;

    /// <summary>
    /// 两块屏是否**不共享任何一条边**（只允许角对角相接）。
    ///
    /// 这是本方案真正要达成的条件：主屏四条边的外侧都不属于对方 →
    /// 贴着边停住的光标，墨迹只会伸进「没有屏幕的地方」。
    /// </summary>
    public static bool SharesNoEdge(ScreenRect primary, ScreenRect other)
    {
        if (primary.IsEmpty || other.IsEmpty)
        {
            return true;
        }

        var overlapX = Math.Min(primary.Right, other.Right) - Math.Max(primary.X, other.X);
        var overlapY = Math.Min(primary.Bottom, other.Bottom) - Math.Max(primary.Y, other.Y);

        // 面积重叠（非法布局）→ 当然不算「无接缝」。
        if (overlapX > 0 && overlapY > 0)
        {
            return false;
        }

        // 恰好在一个轴上相接、另一个轴上有正长度重叠 → 共享一条边。
        if (overlapX == 0 && overlapY > 0)
        {
            return false;
        }

        if (overlapY == 0 && overlapX > 0)
        {
            return false;
        }

        // 其余（角对角相接 / 完全分离）→ 不共享任何一条边。
        return true;
    }

    /// <summary>
    /// 副屏是否已经在主屏的净空之外（即主屏任意位置的光标墨迹都碰不到它）。
    /// </summary>
    /// <param name="primary">主屏矩形。</param>
    /// <param name="other">另一块屏的矩形。</param>
    /// <param name="clearance">墨迹净空宽度（物理像素）。0 = 只要求不重叠。</param>
    public static bool IsSeamFree(ScreenRect primary, ScreenRect other, int clearance = DefaultClearance)
    {
        if (primary.IsEmpty || other.IsEmpty)
        {
            return true;
        }

        return !other.IntersectsWith(Inflate(primary, Math.Max(0, clearance)));
    }

    /// <summary>
    /// 算出「把副屏挪到主屏不共享任何一条边」要挪到哪。
    ///
    /// <para>只改纵向（实测横向被 Windows 当派生量忽略）；
    /// 目标位置是**相接**的（Windows 会把缝吸掉，见类型注释）。</para>
    ///
    /// <para>副屏的横向位置原样保留 —— 这样它仍然在主屏右边，
    /// 只是整体上移 / 下移到不与主屏的纵向范围重叠。</para>
    /// </summary>
    public static SeamFreePlan Plan(ScreenRect primary, string deviceId, ScreenRect secondary)
    {
        if (SharesNoEdge(primary, secondary))
        {
            return new SeamFreePlan(deviceId, secondary, secondary, SeamFreeKind.AlreadyFree);
        }

        var overlapX = Math.Min(primary.Right, secondary.Right) - Math.Max(primary.X, secondary.X);
        var overlapY = Math.Min(primary.Bottom, secondary.Bottom) - Math.Max(primary.Y, secondary.Y);

        // 共享一条**横边**（副屏在主屏正上 / 正下方，横向有重叠）→ 只挪纵向消不掉：
        // 横向重叠还在，挪到哪两块屏都还会贴着一条横边（实测横向位置改不动）。
        if (overlapX > 0)
        {
            return new SeamFreePlan(deviceId, secondary, secondary, SeamFreeKind.CannotFix);
        }

        // 共享一条**竖边**（副屏在主屏左 / 右）→ 把纵向范围挪到不重叠即可。
        // 默认往上：残留角落在主屏右上角（比右下角少被用到，任务栏在下面）。
        // 只有当副屏本来就完全在主屏下方时才往下（少挪一点）。
        var secondaryIsBelow = secondary.Y >= primary.Bottom;

        var targetY = secondaryIsBelow
            ? primary.Bottom
            : primary.Y - secondary.Height;

        var target = secondary.Moved(0, targetY - secondary.Y);
        var kind = secondaryIsBelow ? SeamFreeKind.Below : SeamFreeKind.Above;

        // 兜底自检：挪完仍然共享边（比如算出来的位置又贴上了）→ 明确报「无法消除」。
        if (!SharesNoEdge(primary, target))
        {
            return new SeamFreePlan(deviceId, secondary, secondary, SeamFreeKind.CannotFix);
        }

        return new SeamFreePlan(deviceId, secondary, target, kind);
    }

    /// <summary>
    /// 角对角相接留下的**残留角**：主屏上仍然可能漏墨迹的那一小块。
    ///
    /// <para>副屏挪到上方后，它与主屏只在右上角相接：
    /// 主屏右缘最上面一小段（热点 y &lt; 墨迹上延伸）与顶缘最右边一小段
    /// （热点 x &gt; 右缘 − 墨迹右延伸）的墨迹仍可能伸进副屏。
    /// 引擎会按实际矩形自动把内缩限制在这一小块（<c>SeamCursorZones</c>），
    /// 本方法只用于诊断与测试。</para>
    /// </summary>
    /// <param name="primary">主屏矩形。</param>
    /// <param name="other">副屏（已挪开）的矩形。</param>
    /// <param name="ink">墨迹范围（物理像素）。</param>
    /// <returns>残留角矩形；两块屏完全分离时为空矩形。</returns>
    public static ScreenRect ResidualCorner(ScreenRect primary, ScreenRect other, CursorInk ink)
    {
        if (primary.IsEmpty || other.IsEmpty)
        {
            return default;
        }

        // 热点 h 的墨迹盒 = [h.x − L, h.x + R] × [h.y − U, h.y + D]。
        // 它碰到副屏 ⇔ h.x ∈ [副屏.X − R, 副屏.Right + L] 且 h.y ∈ [副屏.Y − D, 副屏.Bottom + U]。
        var x0 = Math.Max(primary.X, other.X - ink.Right);
        var x1 = Math.Min(primary.Right, other.Right + ink.Left);
        var y0 = Math.Max(primary.Y, other.Y - ink.Down);
        var y1 = Math.Min(primary.Bottom, other.Bottom + ink.Up);

        return x1 > x0 && y1 > y0 ? new ScreenRect(x0, y0, x1 - x0, y1 - y0) : default;
    }

    /// <summary>墨迹范围（相对热点，物理像素）。与 <c>CursorBoundary.Ink</c> 同义，避免 Core 内部循环依赖。</summary>
    public readonly record struct CursorInk(int Left, int Right, int Up, int Down);

    /// <summary>
    /// 过界手势 / 布局编辑期间的**光标跨屏映射**（纯几何）。
    ///
    /// <para><b>为什么需要</b>：副屏被挪到主屏上方后，物理上它仍在主屏右边，但桌面上不与主屏共享边；
    /// 而 Windows 把光标限制在<b>显示器矩形的并集</b>内（实测 <c>SetCursorPos(3000,900)</c> 被夹回
    /// <c>(2879,900)</c>）→ 光标进不了中间那片无人区。所以要主动把「顶着边缘推」的光标映射过去。</para>
    ///
    /// <para><b>规则</b>：</para>
    /// <list type="bullet">
    /// <item>离开边：<b>朝对面那一侧</b>的边（主屏→副屏用副屏所在的一侧；副屏→主屏用相反的一侧）；</item>
    /// <item>落点：<b>目标屏朝向出发屏的那条边</b>（从右边缘出去 → 落在目标左边缘；从左边缘出去 → 落在目标右边缘）；</item>
    /// <item>纵向：按副屏位移换算（主屏→副屏加 Δ，副屏→主屏减 Δ），再夹进目标矩形。</item>
    /// </list>
    /// </summary>
    /// <param name="primary">主屏矩形。</param>
    /// <param name="secondaryBefore">副屏**挪之前**的矩形（决定它原本在主屏哪一侧）。</param>
    /// <param name="secondaryAfter">副屏**挪之后**的矩形。</param>
    /// <param name="x">光标当前 x。</param>
    /// <param name="y">光标当前 y。</param>
    /// <param name="fromPrimary">光标此刻是否在主屏上。</param>
    /// <param name="targetX">映射后的 x。</param>
    /// <param name="targetY">映射后的 y。</param>
    /// <returns>是否需要映射（光标不在过界那条边上时返回 false）。</returns>
    public static bool TryMapAcross(
        ScreenRect primary,
        ScreenRect secondaryBefore,
        ScreenRect secondaryAfter,
        int x,
        int y,
        bool fromPrimary,
        out int targetX,
        out int targetY)
    {
        targetX = x;
        targetY = y;

        var from = fromPrimary ? primary : secondaryAfter;
        var to = fromPrimary ? secondaryAfter : primary;

        // 调用方必须先确认光标在出发屏上；这里再兜一层，避免把任意点当成「顶住边缘」。
        if (!from.Contains(new ScreenRect(x, y, 1, 1)))
        {
            return false;
        }

        // 副屏原本在主屏的哪一侧（无接缝布局只改纵向，横向关系不变；这里按**挪之前**的矩形判）。
        var side = ClassifySide(primary, secondaryBefore);
        if (side == SeamSide.None)
        {
            return false;
        }

        // 从主屏出去 → 顶住主屏朝副屏那一侧的边；从副屏出去 → 顶住副屏朝主屏那一侧的边（相反）。
        var leaveSide = fromPrimary ? side : Opposite(side);

        // 落点 = 目标屏朝向出发屏的那条边；另一轴按位移换算后夹进目标矩形。
        var deltaX = secondaryAfter.X - secondaryBefore.X;
        var deltaY = secondaryAfter.Y - secondaryBefore.Y;

        switch (leaveSide)
        {
            case SeamSide.Right:
                if (x < from.Right - 1)
                {
                    return false;
                }

                targetX = to.X;
                targetY = Clamp(fromPrimary ? y + deltaY : y - deltaY, to.Y, to.Bottom);
                return true;

            case SeamSide.Left:
                if (x > from.X)
                {
                    return false;
                }

                targetX = to.Right - 1;
                targetY = Clamp(fromPrimary ? y + deltaY : y - deltaY, to.Y, to.Bottom);
                return true;

            case SeamSide.Bottom:
                if (y < from.Bottom - 1)
                {
                    return false;
                }

                targetY = to.Y;
                targetX = Clamp(fromPrimary ? x + deltaX : x - deltaX, to.X, to.Right);
                return true;

            case SeamSide.Top:
                if (y > from.Y)
                {
                    return false;
                }

                targetY = to.Bottom - 1;
                targetX = Clamp(fromPrimary ? x + deltaX : x - deltaX, to.X, to.Right);
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// 过界方向是不是**横向**（副屏在主屏左 / 右）→ 推力检测该盯哪个坐标。
    ///
    /// <para>横向过界盯 <c>x</c>，纵向过界（副屏在主屏上 / 下）盯 <c>y</c>。
    /// 盯错坐标会把「沿着边界滑动」误判成「还在走」。</para>
    /// </summary>
    public static bool IsHorizontalCrossing(ScreenRect primary, ScreenRect secondaryBefore)
        => ClassifySide(primary, secondaryBefore) is SeamSide.Right or SeamSide.Left;

    /// <summary>副屏原本在主屏的哪一侧（只认「紧贴或带空洞的相邻」，斜角 / 分离返回 None）。</summary>
    private static SeamSide ClassifySide(ScreenRect primary, ScreenRect secondary)
    {
        var overlapX = Math.Min(primary.Right, secondary.Right) - Math.Max(primary.X, secondary.X);
        var overlapY = Math.Min(primary.Bottom, secondary.Bottom) - Math.Max(primary.Y, secondary.Y);

        if (secondary.X >= primary.Right && overlapY > 0)
        {
            return SeamSide.Right;
        }

        if (secondary.Right <= primary.X && overlapY > 0)
        {
            return SeamSide.Left;
        }

        if (secondary.Y >= primary.Bottom && overlapX > 0)
        {
            return SeamSide.Bottom;
        }

        if (secondary.Bottom <= primary.Y && overlapX > 0)
        {
            return SeamSide.Top;
        }

        return SeamSide.None;
    }

    private static SeamSide Opposite(SeamSide side) => side switch
    {
        SeamSide.Right => SeamSide.Left,
        SeamSide.Left => SeamSide.Right,
        SeamSide.Bottom => SeamSide.Top,
        SeamSide.Top => SeamSide.Bottom,
        _ => SeamSide.None,
    };

    private static int Clamp(int value, int min, int maxExclusive)
        => Math.Clamp(value, min, Math.Max(min, maxExclusive - 1));

    /// <summary>把矩形四边各外扩 <paramref name="amount"/> 像素。</summary>
    private static ScreenRect Inflate(ScreenRect rect, int amount)
        => new(rect.X - amount, rect.Y - amount, rect.Width + (amount * 2), rect.Height + (amount * 2));
}
