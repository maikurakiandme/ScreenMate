using ScreenMate.Core.Display;

namespace ScreenMate.Core.Takeover;

/// <summary>
/// 兼容引擎（v1）：光标裁剪 + 置顶容器。跨所有 Windows 版本可用，不改显示拓扑。
/// 局限：窗口仍可能被系统放到副屏 → 由 WindowGuard 兜底搬回（假象而非物理隔离）。
///
/// 光标约束分四层（详见 docs/design/10-takeover-robustness.md 与 docs/design/21-seam-clipped-cursor.md）：
/// 1. ClipCursor 裁剪（主机制）：光标被系统限制在**光标可活动矩形**内；
/// 2. 焦点切换钩子：Windows 切换前台窗口时会**清掉裁剪矩形**，钩子立刻补上；
/// 3. 位置硬约束（<see cref="ContainCursor"/>）：裁剪失效期间光标越界就立刻拉回来；
/// 4. 图像边界：前三层都只管**位置**，管不到**位图绘制范围**。
///    - 精确模式：裁剪矩形 = 主屏完整矩形 → 热点精确到屏幕边缘（与单屏一致），
///      代价是光标图像会有一小截画到旁边的显示器上；
///    - 保守模式：裁剪矩形在相邻边按墨迹范围内缩 → 图像绝不越界，
///      代价是那一条边差一个光标宽度够不到；
///    - 智能模式（接缝裁剪光标）：把**系统光标位图**在接缝侧裁透明（<see cref="ISeamClipper"/>），
///      硬件光标平面无内容可画 → 碎片物理上不存在；裁剪深度随距离收缩到 0，
///      热点仍能到屏幕最边缘（观感与单屏一致）。位置内缩随裁剪深度动态放松，
///      任何时刻「画出来的墨迹 ≤ 热点距接缝距离 − 1」的不变式由
///      <see cref="SeamClipPlanner"/> 保证；位图替换不生效时自动退化为保守行为。
/// </summary>
/// <para>线程安全（2026-12-04）：本类的 public 入口全部在 <c>_gate</c> 下执行，
/// <b>private 方法默认调用方已持锁</b>（RefreshBoundary / EnsureClip / RunSeamClipTick …）。
/// 规矩见 <c>_gate</c> 字段的说明：不持锁 await、锁内只调纯 sink、宿主回调锁外发。</para>
///
/// <para>锁的代价：<c>SetSmartBoundary</c> 里的 <c>Prepare</c>（拉看门狗）会持锁几十毫秒，
/// 16ms 循环这几帧会被推迟 —— 只发生在切模式时，且那时裁剪状态本来就在变，可以接受。</para>
/// </summary>
public sealed class CompatDisplayEngine : IDisplayEngine
{
    /// <summary>被外部改写裁剪时的上报节流：这段时间内最多报一次，避免日志刷屏。</summary>
    private static readonly TimeSpan TamperReportInterval = TimeSpan.FromSeconds(10);

    /// <summary>光标越界被拉回时的上报节流。</summary>
    private static readonly TimeSpan ContainReportInterval = TimeSpan.FromSeconds(10);

    private readonly ICursorClipper _clipper;
    private readonly ITakeoverSurface _surface;
    private readonly Action<string> _log;
    private readonly Action<string>? _onTampered;
    private readonly ICursorMetricsProvider? _cursorMetrics;
    private readonly ISeamClipper? _seamClipper;
    private readonly IRawCursorPosition? _rawPosition;
    private readonly ICursorVisibilityProvider? _cursorVisibility;
    private readonly SeamClipPlanner _planner = new();

    /// <summary>
    /// 引擎状态锁（2026-12-04 补）。
    ///
    /// <para><b>为什么需要</b>：这个引擎同时被四个线程调 ——
    /// ① 16ms 光标硬约束（ThreadPool）、② 250ms 看门狗（ThreadPool）、
    /// ③ 过界手势 30ms 轮询 → <see cref="SetCursorClipSuspended"/>（ThreadPool）、
    /// ④ UI 线程（前台窗口钩子 / 设置保存 / 进出接管）。
    /// 而它有二十来个可变字段（裁剪矩形、挂起标志、模式标志、接缝计划、速度采样…），
    /// 之前一个锁都没有。后果类别很具体：<b>布局编辑 / 过界手势解锁期间，
    /// 16ms 循环可能按旧状态把光标裁回主屏</b>（用户正在副屏上拖卡片）。</para>
    ///
    /// <para><b>锁的规矩（改这个文件必须遵守）</b>：
    /// ① <b>不许持锁 await</b>（<c>ShowAsync</c> / <c>HideAsync</c> 都要在锁外）——
    /// 否则 WebView2 初始化那几秒会把 16ms 循环整段卡死；
    /// ② 锁内只允许调「纯 sink」与自带锁的 Win32 封装（<c>_log</c>、<c>_clipper</c>、
    /// <c>_cursorMetrics</c>、<c>_seamClipper</c>、<c>_rawPosition</c>）；
    /// ③ <b>会回调宿主 UI 的（<c>_onTampered</c>）必须在锁外发</b>——它在宿主那边会
    /// <c>Dispatcher.Invoke</c>，持锁发就是「ThreadPool 等 UI、UI 等锁」的死锁。
    /// 所以篡改上报改成「锁内判定 + 锁外发送」（<see cref="TakeTamperReport"/>）。</para>
    /// </summary>
    private readonly object _gate = new();

    /// <summary>智能模式：接缝侧裁剪系统光标位图（副屏边缘无碎片 + 边缘完全可达）。</summary>
    private bool _smartBoundary;

    /// <summary>主屏真实矩形（裁剪与热区的基准）。</summary>
    private ScreenRect _primaryRect;

    /// <summary>全部显示器（含主屏），用来判断哪条边与其它屏相邻。</summary>
    private IReadOnlyList<MonitorBounds> _monitors = Array.Empty<MonitorBounds>();

    /// <summary>除主屏外的显示器（提前算好，避免 16ms 轮询里反复分配）。</summary>
    private IReadOnlyList<MonitorBounds> _otherMonitors = Array.Empty<MonitorBounds>();

    /// <summary>主屏 DPI（光标按主屏 DPI 绘制，墨迹范围按它换算）。</summary>
    private int _primaryDpi = CursorBoundary.DefaultDpi;

    /// <summary>光标可活动矩形（实际裁剪矩形）。</summary>
    private ScreenRect? _clipRect;

    /// <summary>保守模式：裁剪矩形在相邻边内缩，图像绝不越界（代价：边缘够不到）。</summary>
    private bool _conservativeBoundary;

    /// <summary>上次真正写进系统的裁剪矩形（用来区分「被改写」与「我们自己的旧值」）。</summary>
    private ScreenRect? _appliedRect;

    /// <summary>智能模式下的接缝接管带（主屏与副屏相邻的那几条边）。</summary>
    private IReadOnlyList<SeamCursorZone> _seamZones = Array.Empty<SeamCursorZone>();

    /// <summary>接缝裁剪失败（读不到位图 / 替换校验不过 / 看门狗拉不起来）→ 退回保守模式。</summary>
    private bool _seamFallback;

    /// <summary>最近一次接缝裁剪计划（位置兜底内缩用它的 EffectiveInk）。</summary>
    private SeamClipPlan? _lastPlan;

    /// <summary>上次光标位置与采样时间（算速度 → 横向提前量）。</summary>
    private int _lastVelocityX, _lastVelocityY;
    private DateTime _lastVelocitySample = DateTime.MinValue;
    private double _cursorVelocity;

    /// <summary>接管/还原日志的节流：鼠标在带边缘抖动时不会把日志刷爆。</summary>
    private DateTime _lastSeamReport = DateTime.MinValue;

    /// <summary>已记过日志的接管带签名（变了才重记，避免 16ms 循环刷屏）。</summary>
    private string _seamZoneSignature = string.Empty;

    private bool _suspended;
    private DateTime _lastTamperReport = DateTime.MinValue;
    private DateTime _lastContainReport = DateTime.MinValue;

    /// <summary>上次记录的光标状态（用于「状态变化才记日志」；null = 还没记过）。</summary>
    private bool? _lastCursorVisible;

    private bool? _lastCursorClippable;


    public CompatDisplayEngine(
        ICursorClipper clipper,
        ITakeoverSurface surface,
        Action<string>? log = null,
        Action<string>? onTampered = null,
        ICursorMetricsProvider? cursorMetrics = null,
        bool conservativeBoundary = false,
        ISeamClipper? seamClipper = null,
        bool smartBoundary = false,
        IRawCursorPosition? rawPosition = null,
        ICursorVisibilityProvider? cursorVisibility = null)
    {
        _clipper = clipper;
        _surface = surface;
        _log = log ?? (_ => { });
        _onTampered = onTampered;
        _cursorMetrics = cursorMetrics;
        _conservativeBoundary = conservativeBoundary;
        _seamClipper = seamClipper;
        _smartBoundary = smartBoundary;
        _rawPosition = rawPosition;
        _cursorVisibility = cursorVisibility;
    }

    /// <summary>切换光标边界模式（设置保存后立即生效，无需重启接管）。</summary>
    public void SetConservativeBoundary(bool conservative)
    {
        lock (_gate)
        {
            if (_conservativeBoundary == conservative)
            {
                return;
            }

            _conservativeBoundary = conservative;
            if (conservative)
            {
                _smartBoundary = false;
                RestoreSeamClip();
            }

            ApplyBoundary();
        }
    }

    /// <summary>切换到智能模式（接缝裁剪光标）。</summary>
    public void SetSmartBoundary(bool smart)
    {
        lock (_gate)
        {
            if (_smartBoundary == smart)
            {
                return;
            }

            _smartBoundary = smart;
            if (smart)
            {
                _conservativeBoundary = false;
                _seamFallback = false;
                _lastPlan = null;

                // 运行中切到智能模式：也要准备裁剪执行器（调用方在 UI 线程）。
                _seamClipper?.Prepare(_primaryDpi);
            }
            else
            {
                RestoreSeamClip();
            }

            ApplyBoundary();
        }
    }

    /// <summary>重算边界并立刻重裁（模式切换后调用）。<b>调用方必须已持锁。</b></summary>
    private void ApplyBoundary()
    {
        RefreshBoundary();
        if (_clipRect is not null && !_suspended)
        {
            _clipper.ClipTo(_clipRect.Value);
            _appliedRect = _clipRect;
        }
    }

    public async Task EnterTakeoverAsync(TakeoverContext context, CancellationToken cancellationToken = default)
    {
        bool smart;
        bool conservative;
        lock (_gate)
        {
            _suspended = false;
            _seamFallback = false;
            _lastPlan = null;
            smart = _smartBoundary;
            conservative = _conservativeBoundary;
        }

        // 裁剪执行器准备（UI 线程）：快照原始光标 + 拉起崩溃看门狗。
        // 看门狗要几十毫秒，必须提前拉好——第一次换图之前它就得在场。
        await ApplyContextAsync(context, prepareSeamClipper: smart, cancellationToken);

        _log(smart
            ? "光标边界：智能模式（接缝裁剪光标 → 副屏边缘无碎片，热点仍能到屏幕最边缘）。"
            : conservative
                ? "光标边界：保守模式（相邻边按光标墨迹范围内缩 → 图像绝不越界，代价是那一条边差一点够不到）。"
                : "光标边界：精确模式（裁剪矩形=主屏完整矩形 → 光标能到屏幕最边缘，代价是副屏左缘可能出现一小截光标碎片）。");
    }

    /// <summary>
    /// 无缝迁移（拓扑变了但接管继续）：容器挪到新副屏 + 光标裁到新主屏 + 重算接缝边界。
    /// 不重置接缝裁剪的原始快照——此刻系统光标槽位里可能正画着裁剪变体，
    /// 重拍快照会把变体当原始图存下来（<c>Prepare</c> 本身幂等，只更新 DPI 换算基准）。
    /// </summary>
    public async Task ReconfigureAsync(TakeoverContext context, CancellationToken cancellationToken = default)
    {
        bool prepare;
        lock (_gate)
        {
            prepare = _smartBoundary && !_seamFallback;
        }

        await ApplyContextAsync(context, prepareSeamClipper: prepare, cancellationToken);
    }

    /// <summary>套用新接管上下文：上屏 + 重算边界 + 立即重裁（进入与迁移共用）。</summary>
    private async Task ApplyContextAsync(TakeoverContext context, bool prepareSeamClipper, CancellationToken cancellationToken)
    {
        // 上屏在锁外（WebView2 初始化可能几秒；持锁 await 会把 16ms 循环整段卡死）。
        await _surface.ShowAsync(context.SecondaryScreen, cancellationToken);

        lock (_gate)
        {
            _primaryRect = context.PrimaryScreen;
            _monitors = context.Monitors ?? Array.Empty<MonitorBounds>();
            _otherMonitors = _monitors.Where(m => !m.Rect.Equals(_primaryRect)).ToList();
            _primaryDpi = context.PrimaryDpi > 0 ? context.PrimaryDpi : CursorBoundary.DefaultDpi;

            if (prepareSeamClipper)
            {
                _seamClipper?.Prepare(_primaryDpi);
            }

            RefreshBoundary();
            _appliedRect = null;
            if (_clipRect is null || _suspended)
            {
                return;
            }

            if (!_clipper.ClipTo(_clipRect.Value))
            {
                _log("警告：光标裁剪失败（ClipCursor 未生效）。");
            }
            else
            {
                _appliedRect = _clipRect;
            }
        }
    }

    public void ReassertCursorClip()
    {
        string? tamper = null;

        lock (_gate)
        {
            // 过界手势解锁 / 编辑布局期间不重裁，否则光标会被拉回主屏。
            if (_suspended || _clipRect is null)
            {
                return;
            }

            RefreshBoundary();
            tamper = EnsureClip(_clipRect!.Value);
        }

        // 锁外发（见 _gate 的说明：宿主那边会 Dispatcher.Invoke）。
        ReportTampered(tamper);
    }

    /// <summary>
    /// 光标硬约束（高频调用，16ms 一轮）：
    /// 0. 接缝裁剪 tick（智能模式）：决定裁剪深度、按需换图（不变式在这里维护）；
    /// 1. 裁剪矩形不对（被清掉/被改写）→ 立刻补上（不走上报路径，避免刷屏）；
    /// 2. 光标已经越出可活动矩形 → 立刻拉回边界内。
    ///
    /// 第 2 步是「精准只在主屏内」的保证：裁剪矩形只是**限制光标位置**，
    /// 它被清掉的瞬间光标是自由的，等看门狗补上之前已经能跑到副屏上。
    /// </summary>
    public void ContainCursor()
    {
        string? tamper = null;

        lock (_gate)
        {
            if (_suspended || _clipRect is null)
            {
                return;
            }

            if (!_clipper.TryGetCursorPosition(out var x, out var y))
            {
                return;
            }

            TrackVelocity(x, y);
            ReportCursorState(_cursorVisibility?.IsCursorVisible ?? true, null, LastInk());
            RunSeamClipTick(x, y);
            RefreshBoundary();
            var rect = _clipRect.Value;

            // 1) 裁剪补齐（焦点切换 / 外部程序清掉后第一时间恢复）。
            tamper = EnsureClip(rect);

            // 2) 位置硬约束：越界就拉回。
            if (x < rect.X || x >= rect.Right || y < rect.Y || y >= rect.Bottom)
            {
                var clampedX = Math.Clamp(x, rect.X, rect.Right - 1);
                var clampedY = Math.Clamp(y, rect.Y, rect.Bottom - 1);
                if (_clipper.MoveCursorTo(clampedX, clampedY))
                {
                    ReportContained(x, y, clampedX, clampedY);
                }
            }
        }

        // 锁外发（见 _gate 的说明）。
        ReportTampered(tamper);
    }

    /// <summary>
    /// 接缝裁剪 tick（智能模式）：<see cref="SeamClipPlanner"/> 算出裁剪深度，
    /// <see cref="ISeamClipper"/> 换图并读回校验。失败整体退回保守模式。
    /// </summary>
    private void RunSeamClipTick(int x, int y)
    {
        if (!_smartBoundary || _seamFallback || _seamClipper is null || _seamZones.Count == 0)
        {
            return;
        }

        int? rawX = null;
        int? rawY = null;
        var inputActive = false;
        if (_rawPosition is not null)
        {
            if (_rawPosition.TryGetRawPosition(out var rx, out var ry))
            {
                rawX = rx;
                rawY = ry;
            }

            inputActive = _rawPosition.IsInputActive;
        }

        var metrics = _cursorMetrics?.GetMetrics() ?? CursorMetrics.Default;
        var shapeInk = CursorBoundary.GetInk(metrics, _primaryDpi);

        // 屏幕上此刻有没有光标（应用接管鼠标时可能自己藏了光标 → 没有任何墨迹会越过接缝，
        // docs/design/35）。读不到时保守按「可见」处理。
        var visible = _cursorVisibility?.IsCursorVisible ?? true;

        var plan = _planner.Tick(new SeamClipTick(
            x, y, rawX, rawY, inputActive, shapeInk, _seamClipper.SafeDepth, _seamZones, CurrentCrossLead(), visible));
        _lastPlan = plan;

        if (!plan.Engaged)
        {
            if (_seamClipper.IsClipping)
            {
                _seamClipper.Restore();
                ReportSeam("接缝裁剪：离开接缝带，已还原系统光标。");
            }

            return;
        }

        // 光标不可见：保持已装的裁剪变体待命，**不换图**——
        // ① 此刻读到的光标句柄不可信（隐藏态下 GetCursorInfo 给空句柄，兜底的 GetCursor 是本线程的）；
        // ② 应用恢复显示光标时若用的是系统光标，显示的就是我们裁过的版本 → 不会漏一帧碎片。
        if (!visible)
        {
            return;
        }

        var result = _seamClipper.TryApply(plan.TargetDepth);
        ReportCursorState(
            visible: true,
            clippable: result != SeamClipResult.ShapeNotClippable,
            ink: shapeInk);

        if (result == SeamClipResult.Failed)
        {
            _seamFallback = true;
            _lastPlan = null;
            _seamClipper.Restore();
            _log("接缝裁剪位图失败 → 退回保守模式（副屏边缘不会出碎片，但那条边差一点够不到）。");
            ApplyBoundary();
            return;
        }

        if (result == SeamClipResult.Applied)
        {
            ReportSeam($"接缝裁剪：已换图（右{plan.TargetDepth.Right} 左{plan.TargetDepth.Left} 上{plan.TargetDepth.Top} 下{plan.TargetDepth.Bottom}）。");
        }
    }

    /// <summary>追踪光标速度（指数平滑，px/ms）→ 横向提前量。</summary>
    private void TrackVelocity(int x, int y)
    {
        var now = DateTime.UtcNow;
        var elapsed = (now - _lastVelocitySample).TotalMilliseconds;
        if (elapsed < 1 || elapsed > 200)
        {
            _lastVelocityX = x;
            _lastVelocityY = y;
            _lastVelocitySample = now;
            return;
        }

        var dx = x - _lastVelocityX;
        var dy = y - _lastVelocityY;
        var instant = Math.Sqrt((double)dx * dx + (dy * dy)) / elapsed;
        _cursorVelocity = (_cursorVelocity * 0.5) + (instant * 0.5);
        _lastVelocityX = x;
        _lastVelocityY = y;
        _lastVelocitySample = now;
    }

    /// <summary>
    /// 横向提前量（物理像素）：盖住裁剪矩形切换的时延（一轮 16ms）。
    /// 速度越快提前量越大（20ms 位移，封顶 240px）→ 快速贴边滑动也不会在接缝两端露碎片。
    /// </summary>
    private int CurrentCrossLead()
        => SeamClipPlanner.SafetyMargin + (int)Math.Min(240, Math.Max(0, _cursorVelocity * 20));

    /// <summary>退出接缝裁剪（还原系统光标）。</summary>
    private void RestoreSeamClip()
    {
        if (_seamClipper is not null && _seamClipper.IsClipping)
        {
            try
            {
                _seamClipper.Restore();
            }
            catch (Exception ex)
            {
                _log($"还原系统光标失败：{ex.Message}");
            }
        }
    }

    /// <summary>接管/还原的日志（节流 1s）：鼠标在带边缘抖动时不会刷屏。</summary>
    private void ReportSeam(string message)
    {
        var now = DateTime.UtcNow;
        if (now - _lastSeamReport < TimeSpan.FromSeconds(1))
        {
            return;
        }

        _lastSeamReport = now;
        _log(message);
    }

    /// <summary>接管带变了才记一行日志（16ms 循环里调用，不能每次都记）。</summary>
    private void LogSeamZones()
    {
        var signature = string.Join("|", _seamZones.Select(zone =>
            $"{zone.Edge}:{zone.EnterDistance}:{zone.Range}"));

        if (string.Equals(signature, _seamZoneSignature, StringComparison.Ordinal))
        {
            return;
        }

        _seamZoneSignature = signature;
        foreach (var zone in _seamZones)
        {
            _log($"接缝接管带：{zone.Edge} 边，带宽 {zone.CrossDistance}px，范围 {zone.Range}。");
        }
    }

    public void SetCursorClipSuspended(bool suspended)
    {
        lock (_gate)
        {
            if (_suspended == suspended)
            {
                return;
            }

            _suspended = suspended;
            if (suspended)
            {
                _clipper.Release();
                RestoreSeamClip();
                return;
            }

            // 恢复：立即重新裁剪，不等看门狗。
            // 这里不走 EnsureClip：挂起期间裁剪本来就被我们主动解除了，不该报成「被外部程序篡改」。
            RefreshBoundary();
            if (_clipRect is not null)
            {
                _clipper.ClipTo(_clipRect.Value);
                _appliedRect = _clipRect;
            }
        }
    }

    public async Task ExitTakeoverAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            RestoreSeamClip();
            _lastPlan = null;
            _clipper.Release();
            _clipRect = null;
            _appliedRect = null;
            _seamZones = Array.Empty<SeamCursorZone>();
        }

        // 撤下容器在锁外（见 _gate 的说明：不持锁 await）。
        await _surface.HideAsync(cancellationToken);
    }

    /// <summary>
    /// 保证系统里的裁剪矩形就是我们要的那个。
    ///
    /// 三种情况：
    /// - 已经是我们的矩形 → 什么都不做；
    /// - 被清掉 / 被重置为更大范围（Windows 切前台窗口的默认行为）→ 静默恢复；
    /// - 被改写成别的区域 → 恢复并上报（有第三方程序在动光标）。
    /// </summary>
    /// <returns>需要上报给宿主的篡改消息（没有就 null）；<b>调用方必须已持锁</b>。</returns>
    private string? EnsureClip(ScreenRect rect)
    {
        var current = _clipper.GetCurrentClip();
        if (current is not null && current.Value.Equals(rect))
        {
            return null;
        }

        // 「是我们自己刚写过的旧值」也算良性：只是边界微调，不必惊动用户。
        var benign = current is not null
            && (current.Value.Equals(_appliedRect) || current.Value.Contains(rect));

        _clipper.ClipTo(rect);
        _appliedRect = rect;

        return benign ? null : TakeTamperReport(current);
    }

    /// <summary>
    /// 重算光标边界（裁剪矩形）。
    ///
    /// 精确模式：裁剪矩形 = 主屏完整矩形 —— 热点能到屏幕最边缘，和单屏一模一样。
    /// 保守模式：在相邻边按墨迹范围内缩 —— 光标图像绝不越界，代价是那一条边差一点够不到。
    /// 智能模式：内缩 = **正在绘制的墨迹**（含位图替换传播窗口，<see cref="SeamClipPlanner"/> 给出），
    /// 随裁剪深度收缩到「差 2~3 物理像素」——不变式保证图像永不越界。
    ///
    /// **分段处理（2026-11-29 真机验证反馈）**：只有「墨迹真能碰到副屏」的横向带内才内缩；
    /// 没有相邻屏的角落段（比如副屏竖直居中时主屏右缘的上下两段）放开到主屏完整矩形，
    /// 那里光标能顶到屏幕边缘，和单屏一致。
    /// </summary>
    private void RefreshBoundary()
    {
        if (_primaryRect.IsEmpty)
        {
            return;
        }

        var metrics = _cursorMetrics?.GetMetrics() ?? CursorMetrics.Default;

        // 光标可见性：应用接管鼠标并隐藏光标时，屏幕上没有任何墨迹 → 不需要任何位置内缩
        // （docs/design/35：位置内缩 = 真正会被画到接缝另一侧的墨迹）。
        var visible = _cursorVisibility?.IsCursorVisible ?? true;
        var shapeInk = visible
            ? CursorBoundary.GetInk(metrics, _primaryDpi)
            : SeamCursorPolicy.None;

        // 虚拟缝：主屏与相邻屏之间在**桌面上**的空洞（用户可在显示设置里拖出来）。
        // 空洞不属于任何显示器 → 越过接缝的墨迹落进去不会被渲染 →
        // 内缩量可以缩到「墨迹 − 缝宽」→ 死区与漏出同时消失（docs/design/34）。
        var gaps = CurrentGaps();

        // 接缝带：智能模式用它做裁剪接管；保守/降级模式只用来做角落分段判定。
        _seamZones = SeamCursorZones.Compute(
            _primaryRect,
            _otherMonitors,
            metrics,
            _primaryDpi,
            _smartBoundary && !_seamFallback ? SeamClipPlanner.EngageMargin : 0);

        if (_smartBoundary && !_seamFallback)
        {
            // 裁剪执行器可用且确实存在接缝 → 位置内缩跟着裁剪深度走（动态放松）。
            if (_seamClipper is { IsSupported: true } && _seamZones.Count > 0)
            {
                var ink = SeamCursorPolicy.ApplyGap(_lastPlan?.EffectiveInk ?? shapeInk, gaps);
                var rect = CursorBoundary.ComputeInsetRect(_primaryRect, _otherMonitors, ink);
                _clipRect = ChooseClipRect(rect.IsEmpty ? _primaryRect : rect);
                LogSeamZones();
                return;
            }

            // 不可用（读不到位图 / 看门狗拉不起来）→ 退回保守行为。
        }

        if (!_conservativeBoundary && !_smartBoundary)
        {
            _clipRect = _primaryRect;
            return;
        }

        var inset = CursorBoundary.ComputeInsetRect(
            _primaryRect,
            _otherMonitors,
            SeamCursorPolicy.ApplyGap(shapeInk, gaps));

        // 内缩过头（屏太小）时退回主屏原矩形，别把光标关死在框里。
        _clipRect = ChooseClipRect(inset.IsEmpty ? _primaryRect : inset);
    }

    /// <summary>
    /// 分段选择：**每条边独立判定**。
    ///
    /// <para>只有热点落在<b>该边</b>的横向带内，那条边才内缩；其余边放开到主屏完整矩形
    /// （没有相邻屏的角落段，图像根本不会越界 → 光标应该能顶到屏幕边缘，和单屏一致）。</para>
    ///
    /// <para><b>为什么必须逐边判定</b>（2026-12-07 真机 bug）：以前是「落在<b>任意</b>接缝带
    /// → 套用<b>全部</b>边的内缩矩形」。无接缝布局下接缝带变成两条——
    /// 右边只覆盖顶部 18px（<c>Right 边，范围 0,0 2880x18</c>）、
    /// 顶边只覆盖右侧 46px（<c>Top 边，范围 2834,0 46x1800</c>）——
    /// 热点在右缘中段时会命中 <b>Top</b> 带（它是一条竖带），于是<b>右边也被内缩</b>，
    /// 整条右缘都够不到最后一列（日志：<c>光标越出主屏（2879,1104）→ 拉回 2833</c>）。
    /// 逐边判定后，右缘中段只命中 Top 带 → 只内缩顶边 → 右缘完全可达。</para>
    ///
    /// <para>取不到位置时保守取全内缩（宁可留死区也不漏）。</para>
    /// </summary>
    private ScreenRect ChooseClipRect(ScreenRect insetRect)
    {
        if (_seamZones.Count == 0 || insetRect.IsEmpty)
        {
            return insetRect;
        }

        var lead = CurrentCrossLead();
        var hasPos = _clipper.TryGetCursorPosition(out var x, out var y);
        var rx = 0;
        var ry = 0;
        var hasRaw = _rawPosition is not null && _rawPosition.TryGetRawPosition(out rx, out ry);

        if (!hasPos && !hasRaw)
        {
            return insetRect;
        }

        var insetLeft = insetRect.X - _primaryRect.X;
        var insetTop = insetRect.Y - _primaryRect.Y;
        var insetRight = _primaryRect.Right - insetRect.Right;
        var insetBottom = _primaryRect.Bottom - insetRect.Bottom;

        var left = _primaryRect.X;
        var top = _primaryRect.Y;
        var right = _primaryRect.Right;
        var bottom = _primaryRect.Bottom;

        foreach (var zone in _seamZones)
        {
            var inBand = (hasPos && zone.IsInCrossBand(x, y, lead))
                || (hasRaw && zone.IsInCrossBand(rx, ry, lead));

            if (!inBand)
            {
                continue;
            }

            switch (zone.Edge)
            {
                case SeamEdge.Right:
                    right = Math.Min(right, _primaryRect.Right - insetRight);
                    break;
                case SeamEdge.Left:
                    left = Math.Max(left, _primaryRect.X + insetLeft);
                    break;
                case SeamEdge.Top:
                    top = Math.Max(top, _primaryRect.Y + insetTop);
                    break;
                case SeamEdge.Bottom:
                    bottom = Math.Min(bottom, _primaryRect.Bottom - insetBottom);
                    break;
            }
        }

        var result = new ScreenRect(left, top, right - left, bottom - top);
        return result.IsEmpty ? insetRect : result;
    }

    /// <summary>
    /// 裁剪被改写/清空：判定要不要上报（节流）+ 拼消息。<b>锁内调用</b>，只碰自己的字段。
    ///
    /// 调用方（<see cref="EnsureClip"/>）已经排除了良性情况：
    /// 被 Windows 重置为更大范围、或只是我们自己的旧值，都不会走到这里。
    /// 走到这里 = 真的有第三方程序在管光标裁剪，必须让用户知道。
    /// </summary>
    private string? TakeTamperReport(ScreenRect? current)
    {
        var now = DateTime.UtcNow;
        if (now - _lastTamperReport < TamperReportInterval)
        {
            return null;
        }

        _lastTamperReport = now;
        var detail = current is null ? "已被解除" : $"被改写为 {current.Value}";
        return $"检测到外部程序改写了光标裁剪（{detail}），已自动恢复裁剪。";
    }

    /// <summary>把篡改消息发给宿主（记日志 + 托盘提示）。<b>必须锁外调用</b>。</summary>
    private void ReportTampered(string? message)
    {
        if (message is null)
        {
            return;
        }

        _log(message);
        _onTampered?.Invoke(message);
    }

    /// <summary>当前光标形状的墨迹（物理像素，含端点与余量；读不到时用兜底值）。</summary>
    private CursorBoundary.Ink LastInk()
    {
        var metrics = _cursorMetrics?.GetMetrics() ?? CursorMetrics.Default;
        return CursorBoundary.GetInk(metrics, _primaryDpi);
    }

    /// <summary>
    /// 主屏四个方向上的「虚拟缝」宽度（物理像素）。
    ///
    /// <para>缝 = 主屏与相邻显示器在**虚拟桌面**上的空隙。缝不属于任何显示器 →
    /// 不会被任何屏幕渲染 → 光标越过接缝时多出来的那一截落进缝里 → 看不见。</para>
    ///
    /// <para>用户可在「设置 → 系统 → 显示」里把副屏往外拖一条缝（一次性、可撤销、
    /// 不需要改注册表）；程序化改不了（现代 Windows 把横向位置当派生量，docs/design/34）。</para>
    /// </summary>
    private SeamCursorPolicy.SeamGaps CurrentGaps()
    {
        var left = int.MaxValue;
        var right = int.MaxValue;
        var top = int.MaxValue;
        var bottom = int.MaxValue;

        foreach (var other in _otherMonitors)
        {
            var (side, distance, overlap) = SeamGapPlanner.Classify(_primaryRect, other.Rect);
            if (side == SeamSide.None || overlap <= 0)
            {
                continue;
            }

            var gap = Math.Max(0, distance);
            switch (side)
            {
                case SeamSide.Left:
                    left = Math.Min(left, gap);
                    break;
                case SeamSide.Right:
                    right = Math.Min(right, gap);
                    break;
                case SeamSide.Top:
                    top = Math.Min(top, gap);
                    break;
                case SeamSide.Bottom:
                    bottom = Math.Min(bottom, gap);
                    break;
            }
        }

        return new SeamCursorPolicy.SeamGaps(
            left == int.MaxValue ? 0 : left,
            right == int.MaxValue ? 0 : right,
            top == int.MaxValue ? 0 : top,
            bottom == int.MaxValue ? 0 : bottom);
    }

    /// <summary>
    /// 光标状态变化时记一行日志（真机核对用）。
    ///
    /// <para>为什么要记：接管模式下光标的三种状态决定接缝行为完全不同 ——
    /// <b>可见</b>且是系统槽位 → 位图裁剪有效（无死区无漏出）；
    /// <b>可见</b>但是私有光标（应用自绘）→ 裁不动，只能钳位置（死区 = 墨迹宽）；
    /// <b>不可见</b>（应用隐藏了系统光标）→ 没有任何墨迹 → 内缩 = 0（docs/design/35）。
    /// 这三种在日志里一眼可辨，不用猜 —— 全屏游戏这类场景尤其需要（焦点在游戏上，从终端量不到）。</para>
    /// </summary>
    private void ReportCursorState(bool visible, bool? clippable, CursorBoundary.Ink ink)
    {
        var changed = _lastCursorVisible != visible
            || (clippable is not null && _lastCursorClippable != clippable);

        if (!changed)
        {
            return;
        }

        _lastCursorVisible = visible;
        if (clippable is not null)
        {
            _lastCursorClippable = clippable;
        }

        var what = !visible
            ? "不可见（应用隐藏了系统光标 → 位置内缩 = 0，无死区）"
            : clippable == true
                ? "可见 + 系统槽位（位图裁剪有效 → 无死区、无漏出）"
                : "可见 + 私有光标（裁不动 → 只能钳位置，死区 = 墨迹宽）";

        _log($"接缝光标状态：{what}（朝接缝方向的墨迹 右{ink.Right} 左{ink.Left} 下{ink.Down} 上{ink.Up} 物理像素）");
    }

    /// <summary>光标越界被拉回：记日志（节流）。这是「鼠标跑进副屏」的直接证据。</summary>
    private void ReportContained(int x, int y, int clampedX, int clampedY)
    {
        var now = DateTime.UtcNow;
        if (now - _lastContainReport < ContainReportInterval)
        {
            return;
        }

        _lastContainReport = now;
        _log($"光标越出主屏（{x},{y}），已拉回主屏边界（{clampedX},{clampedY}）。");
    }
}
