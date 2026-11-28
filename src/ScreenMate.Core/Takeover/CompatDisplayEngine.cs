using ScreenMate.Core.Display;

namespace ScreenMate.Core.Takeover;

/// <summary>
/// 兼容引擎（v1）：光标裁剪 + 置顶容器。跨所有 Windows 版本可用，不改显示拓扑。
/// 局限：窗口仍可能被系统放到副屏 → 由 WindowGuard 兜底搬回（假象而非物理隔离）。
///
/// 光标约束分四层（详见 docs/design/10-takeover-robustness.md 与 docs/design/14-cursor-boundary-and-layout-fix.md）：
/// 1. ClipCursor 裁剪（主机制）：光标被系统限制在**光标可活动矩形**内；
/// 2. 焦点切换钩子：Windows 切换前台窗口时会**清掉裁剪矩形**，钩子立刻补上；
/// 3. 位置硬约束（<see cref="ContainCursor"/>）：裁剪失效期间光标越界就立刻拉回来；
/// 4. 图像边界：前三层都只管**位置**，管不到**位图绘制范围**。
///    - 精确模式（默认）：裁剪矩形 = 主屏完整矩形 → 热点精确到屏幕边缘（与单屏一致），
///      代价是光标图像可能有一小截画到旁边的显示器上；
///    - 保守模式：裁剪矩形在相邻边按墨迹范围内缩 → 图像绝不越界，
///      代价是那一条边差一个光标宽度够不到。
///    （为什么不能两全：系统光标归「鼠标下方那个窗口的线程」管，托盘程序改不了 —— 详见设计文档。）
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

    private bool _suspended;
    private DateTime _lastTamperReport = DateTime.MinValue;
    private DateTime _lastContainReport = DateTime.MinValue;

    public CompatDisplayEngine(
        ICursorClipper clipper,
        ITakeoverSurface surface,
        Action<string>? log = null,
        Action<string>? onTampered = null,
        ICursorMetricsProvider? cursorMetrics = null,
        bool conservativeBoundary = false)
    {
        _clipper = clipper;
        _surface = surface;
        _log = log ?? (_ => { });
        _onTampered = onTampered;
        _cursorMetrics = cursorMetrics;
        _conservativeBoundary = conservativeBoundary;
    }

    /// <summary>切换光标边界模式（设置保存后立即生效，无需重启接管）。</summary>
    public void SetConservativeBoundary(bool conservative)
    {
        if (_conservativeBoundary == conservative)
        {
            return;
        }

        _conservativeBoundary = conservative;
        RefreshBoundary();
        if (_clipRect is not null && !_suspended)
        {
            _clipper.ClipTo(_clipRect.Value);
            _appliedRect = _clipRect;
        }
    }

    public bool IsAvailable => true;

    public async Task EnterTakeoverAsync(TakeoverContext context, CancellationToken cancellationToken = default)
    {
        await _surface.ShowAsync(context.SecondaryScreen, cancellationToken);
        _primaryRect = context.PrimaryScreen;
        _monitors = context.Monitors ?? Array.Empty<MonitorBounds>();
        _otherMonitors = _monitors.Where(m => !m.Rect.Equals(_primaryRect)).ToList();
        _primaryDpi = context.PrimaryDpi > 0 ? context.PrimaryDpi : CursorBoundary.DefaultDpi;
        _suspended = false;
        RefreshBoundary();
        _appliedRect = null;
        if (_clipRect is not null && !_clipper.ClipTo(_clipRect.Value))
        {
            _log("警告：光标裁剪失败（ClipCursor 未生效）。");
        }
        else
        {
            _appliedRect = _clipRect;
        }

        _log(_conservativeBoundary
            ? "光标边界：保守模式（相邻边按光标墨迹范围内缩 → 图像绝不越界，代价是那一条边差一点够不到）。"
            : "光标边界：精确模式（裁剪矩形=主屏完整矩形 → 光标能到屏幕最边缘，代价是副屏左缘可能出现一小截光标碎片）。");
    }

    public void ReassertCursorClip()
    {
        // 过界手势解锁 / 编辑布局期间不重裁，否则光标会被拉回主屏。
        if (_suspended || _clipRect is null)
        {
            return;
        }

        RefreshBoundary();
        EnsureClip(_clipRect!.Value);
    }

    /// <summary>
    /// 光标硬约束（高频调用，16ms 一轮）：
    /// 1. 裁剪矩形不对（被清掉/被改写）→ 立刻补上（不走上报路径，避免刷屏）；
    /// 2. 光标已经越出可活动矩形 → 立刻拉回边界内。
    ///
    /// 第 2 步是「精准只在主屏内」的保证：裁剪矩形只是**限制光标位置**，
    /// 它被清掉的瞬间光标是自由的，等看门狗补上之前已经能跑到副屏上。
    /// </summary>
    public void ContainCursor()
    {
        if (_suspended || _clipRect is null)
        {
            return;
        }

        RefreshBoundary();
        var rect = _clipRect.Value;

        // 1) 裁剪补齐（焦点切换 / 外部程序清掉后第一时间恢复）。
        EnsureClip(rect);

        // 2) 位置硬约束：越界就拉回。
        if (!_clipper.TryGetCursorPosition(out var x, out var y))
        {
            return;
        }

        if (x >= rect.X && x < rect.Right && y >= rect.Y && y < rect.Bottom)
        {
            return;
        }

        var clampedX = Math.Clamp(x, rect.X, rect.Right - 1);
        var clampedY = Math.Clamp(y, rect.Y, rect.Bottom - 1);
        if (_clipper.MoveCursorTo(clampedX, clampedY))
        {
            ReportContained(x, y, clampedX, clampedY);
        }
    }

    public void SetCursorClipSuspended(bool suspended)
    {
        if (_suspended == suspended)
        {
            return;
        }

        _suspended = suspended;
        if (suspended)
        {
            _clipper.Release();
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

    public async Task ExitTakeoverAsync(CancellationToken cancellationToken = default)
    {
        _clipper.Release();
        _clipRect = null;
        _appliedRect = null;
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
    private void EnsureClip(ScreenRect rect)
    {
        var current = _clipper.GetCurrentClip();
        if (current is not null && current.Value.Equals(rect))
        {
            return;
        }

        // 「是我们自己刚写过的旧值」也算良性：只是边界微调，不必惊动用户。
        var benign = current is not null
            && (current.Value.Equals(_appliedRect) || current.Value.Contains(rect));

        _clipper.ClipTo(rect);
        _appliedRect = rect;

        if (!benign)
        {
            ReportTampered(current);
        }
    }

    /// <summary>
    /// 重算光标边界（裁剪矩形）。
    ///
    /// 精确模式（默认）：裁剪矩形 = 主屏完整矩形 —— 热点能到屏幕最边缘，和单屏一模一样。
    /// 保守模式：在相邻边按墨迹范围内缩 —— 光标图像绝不越界，代价是那一条边差一点够不到。
    /// </summary>
    private void RefreshBoundary()
    {
        if (_primaryRect.IsEmpty)
        {
            return;
        }

        if (!_conservativeBoundary)
        {
            _clipRect = _primaryRect;
            return;
        }

        var metrics = _cursorMetrics?.GetMetrics() ?? CursorMetrics.Default;
        var rect = CursorBoundary.ComputeInsetRect(_primaryRect, _otherMonitors, metrics, _primaryDpi);

        // 内缩过头（屏太小）时退回主屏原矩形，别把光标关死在框里。
        _clipRect = rect.IsEmpty ? _primaryRect : rect;
    }

    /// <summary>
    /// 裁剪被改写/清空：记日志 + 上报（节流）。
    ///
    /// 调用方（<see cref="EnsureClip"/>）已经排除了良性情况：
    /// 被 Windows 重置为更大范围、或只是我们自己的旧值，都不会走到这里。
    /// 走到这里 = 真的有第三方程序在管光标裁剪，必须让用户知道。
    /// </summary>
    private void ReportTampered(ScreenRect? current)
    {
        var now = DateTime.UtcNow;
        if (now - _lastTamperReport < TamperReportInterval)
        {
            return;
        }

        _lastTamperReport = now;
        var detail = current is null ? "已被解除" : $"被改写为 {current.Value}";
        var message = $"检测到外部程序改写了光标裁剪（{detail}），已自动恢复裁剪。";
        _log(message);
        _onTampered?.Invoke(message);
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
