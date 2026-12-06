using ScreenMate.Core.Display;

namespace ScreenMate.Core.Takeover;

/// <summary>接缝裁剪计划器的一次输入（纯数据，方便单测）。</summary>
public sealed record SeamClipTick(
    /// <summary>当前热点位置（可能已被裁剪矩形钳住）。</summary>
    int CursorX,
    int CursorY,

    /// <summary>用户手的真实意图位置（钩子看到的未钳制坐标；取不到传 null）。</summary>
    int? RawX,
    int? RawY,

    /// <summary>最近有鼠标输入事件（用来区分「按住顶线」与「手离开鼠标」）。</summary>
    bool InputActive,

    /// <summary>当前光标墨迹（物理像素、含端点、会话内保守取大）。</summary>
    CursorBoundary.Ink ShapeInk,

    /// <summary>
    /// 正在被绘制的位图可能达到的墨迹（替换传播窗口内的最大值）；
    /// <see cref="CursorClipDepth.None"/> = 没在裁剪（原图）。
    /// </summary>
    CursorClipDepth SafeDepth,

    /// <summary>接缝接管带。</summary>
    IReadOnlyList<SeamCursorZone> Zones,

    /// <summary>横向提前量（速度 × 轮询间隔）：盖住裁剪矩形切换的时延，防止快速贴边滑动时露碎片。</summary>
    int CrossLead = 0,

    /// <summary>
    /// 屏幕上此刻是否有光标被绘制（docs/design/35）。
    /// false = 应用接管鼠标并隐藏了系统光标 → 没有任何墨迹会越过接缝 → 位置内缩 = 0（死区消失）。
    /// 读不到状态时传 true（保守）。
    /// </summary>
    bool CursorVisible = true);

/// <summary>接缝裁剪计划器的一次输出。</summary>
public sealed record SeamClipPlan(
    /// <summary>是否在接管带内（含迟滞）。</summary>
    bool Engaged,

    /// <summary>下一步应生效的裁剪深度（None = 该方向不裁）。</summary>
    CursorClipDepth TargetDepth,

    /// <summary>位置兜底内缩应采用的墨迹（物理像素、含端点）。</summary>
    CursorBoundary.Ink EffectiveInk);

/// <summary>
/// 接缝裁剪计划器：决定「光标位图该裁多深」与「热点位置该内缩多少」。
///
/// <para><b>不变式</b>（本类存在的全部意义）：任何一帧被画出来的光标墨迹都不越过接缝。
/// 硬件光标平面「画在哪」应用管不了，但「画什么」由系统光标位图决定 ——
/// 把位图在接缝侧裁透明，平面就无内容可画（docs/design/21）。</para>
///
/// <para><b>两半保证</b>：
/// ① 位图：裁剪深度 ≤ 热点距接缝距离 − 1 − 安全余量（floor 步长量化，宁深勿浅）；
/// ② 位置：内缩量 ≥ 正在绘制的墨迹（<see cref="SeamClipTick.SafeDepth"/>，含替换传播窗口）。
/// 任何时刻破坏不变式的唯一途径是「位图替换永远不生效」——此时内缩停在全墨迹值，
/// 自动等价于保守模式，不会裸奔。</para>
///
/// <para><b>贴边观感</b>：深度随距离收缩到 0，热点可达屏幕最后一列（差安全余量约 2~3 物理像素），
/// 光标图像被边「裁掉一角」——与单屏把光标裁在屏幕边缘的观感一致。</para>
/// </summary>
public sealed class SeamClipPlanner
{
    /// <summary>裁剪深度的量化步长（物理像素）。</summary>
    public const int Step = 4;

    /// <summary>
    /// 安全余量（物理像素）：盖住栅格化取整与抗锯齿在位图边缘的 1~2px 溢出。
    /// 代价是热点离接缝还差 2~3 物理像素（约 1 逻辑像素，不可察觉）。
    /// </summary>
    public const int SafetyMargin = 2;

    /// <summary>接管带提前量：进带判定比「真会越界」宽这么多（保证换图有时间生效）。</summary>
    public const int EngageMargin = SafetyMargin + Step;

    /// <summary>「按住顶线」判定：位置不动但持续有输入事件，最多顶穿这么多毫秒后不再加深。</summary>
    private static readonly TimeSpan PressWindow = TimeSpan.FromMilliseconds(250);

    private bool _engaged;

    /// <summary>上次热点位置（判「顶线」用）。</summary>
    private int _lastX, _lastY;

    private bool _hasLast;

    /// <summary>顶线累计的加深步数（无原始坐标时的兜底推进）。</summary>
    private int _pressTicks;

    private DateTime _lastInputActive = DateTime.MinValue;

    /// <summary>算出这一轮的裁剪计划（纯逻辑；状态只在实例内）。</summary>
    public SeamClipPlan Tick(SeamClipTick tick)
    {
        var zones = tick.Zones ?? Array.Empty<SeamCursorZone>();

        // 进/出带迟滞：进带看「钳制位置或真实意图」（原始坐标可能已被顶到接缝外），
        // 出带看实际位置（含迟滞余量）；横向带按提前量外扩（角落段不接管，快速滑动不漏）。
        var enterX = tick.RawX ?? tick.CursorX;
        var enterY = tick.RawY ?? tick.CursorY;
        _engaged = _engaged
            ? SeamCursorZones.ShouldKeep(zones, tick.CursorX, tick.CursorY, tick.CrossLead)
            : SeamCursorZones.ShouldTakeOver(zones, enterX, enterY, tick.CrossLead)
              || SeamCursorZones.ShouldTakeOver(zones, tick.CursorX, tick.CursorY, tick.CrossLead);

        if (!_engaged)
        {
            ResetPress();
            return new SeamClipPlan(false, CursorClipDepth.None, tick.ShapeInk);
        }

        var now = DateTime.UtcNow;
        var pressing = tick.InputActive
            && _hasLast
            && Math.Abs(tick.CursorX - _lastX) <= 1
            && Math.Abs(tick.CursorY - _lastY) <= 1;

        if (tick.InputActive)
        {
            _lastInputActive = now;
        }

        if (pressing && now - _lastInputActive <= PressWindow)
        {
            _pressTicks++;
        }
        else if (!pressing)
        {
            ResetPress();
        }

        _lastX = tick.CursorX;
        _lastY = tick.CursorY;
        _hasLast = true;

        var target = CursorClipDepth.None;
        var effective = tick.ShapeInk;

        foreach (var zone in zones)
        {
            var side = zone.Edge;
            var inkExtent = GetExtent(tick.ShapeInk, side);
            if (inkExtent <= 0)
            {
                continue;
            }

            var d = DistanceToSeam(zone, tick.CursorX, tick.CursorY);
            var intentD = tick.RawX is not null && tick.RawY is not null
                ? DistanceToSeam(zone, tick.RawX.Value, tick.RawY.Value)
                : Math.Max(0, d - (_pressTicks * Step));

            // ① 位图：深度 ≤ 距离 − 1 − 余量（floor 量化；≥ 全墨迹就不裁这一侧）。
            var budget = intentD - 1 - SafetyMargin;
            var extent = budget <= 0 ? 0 : Math.Min(inkExtent, (budget / Step) * Step);
            target = target.With(side, extent >= inkExtent ? -1 : extent);

            // ② 位置：内缩 ≥ 正在绘制的墨迹。
            //    画的是原图 → 全墨迹（GetInk 已含余量，不再叠加）；
            //    画的是裁剪变体 → 变体深度 + 余量（盖住资源换算取整）；
            //    传播窗口内可能是旧图（含原图）→ 取最大。
            var safe = tick.SafeDepth.Get(side);
            int drawn;
            if (safe < 0 && extent >= inkExtent)
            {
                drawn = inkExtent;
            }
            else
            {
                var safeExtent = safe < 0 ? inkExtent : safe + SafetyMargin;
                drawn = Math.Max(safeExtent, extent + SafetyMargin);
            }

            effective = SetExtent(effective, side, drawn);
        }

        // 光标被应用隐藏时，屏幕上没有任何墨迹 → 位置内缩 = 0（docs/design/35）。
        // 不变式的另一半（位图裁剪深度）照旧计算，但引擎在光标不可见时不会换图。
        if (!tick.CursorVisible)
        {
            effective = SeamCursorPolicy.None;
        }

        return new SeamClipPlan(true, target, effective);
    }

    /// <summary>热点到接缝第一像素的距离（≥1 表示还没越界）。</summary>
    public static int DistanceToSeam(SeamCursorZone zone, int x, int y) => zone.Edge switch
    {
        SeamEdge.Right => zone.Primary.Right - x,
        SeamEdge.Left => x - zone.Primary.X + 1,
        SeamEdge.Top => y - zone.Primary.Y + 1,
        SeamEdge.Bottom => zone.Primary.Bottom - y,
        _ => int.MaxValue,
    };

    private void ResetPress()
    {
        _pressTicks = 0;
    }

    private static int GetExtent(CursorBoundary.Ink ink, SeamEdge edge) => edge switch
    {
        SeamEdge.Right => ink.Right,
        SeamEdge.Left => ink.Left,
        SeamEdge.Top => ink.Up,
        SeamEdge.Bottom => ink.Down,
        _ => 0,
    };

    private static CursorBoundary.Ink SetExtent(CursorBoundary.Ink ink, SeamEdge edge, int value) => edge switch
    {
        SeamEdge.Right => ink with { Right = value },
        SeamEdge.Left => ink with { Left = value },
        SeamEdge.Top => ink with { Up = value },
        SeamEdge.Bottom => ink with { Down = value },
        _ => ink,
    };
}
