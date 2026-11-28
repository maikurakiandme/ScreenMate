using ScreenMate.Core.Display;

namespace ScreenMate.Core.Takeover;

/// <summary>
/// 兼容引擎（v1）：光标裁剪 + 置顶容器。跨所有 Windows 版本可用，不改显示拓扑。
/// 局限：窗口仍可能被系统放到副屏 → 由 WindowGuard 兜底搬回（假象而非物理隔离）。
///
/// 光标约束分三层（详见 docs/design/10-takeover-robustness.md）：
/// 1. ClipCursor 裁剪（主机制）：光标被系统限制在主屏矩形内；
/// 2. 焦点切换钩子：Windows 切换前台窗口时会**清掉裁剪矩形**，钩子立刻补上；
/// 3. 位置硬约束（<see cref="ContainCursor"/>）：裁剪失效期间光标越界就立刻拉回来。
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
    private ScreenRect? _clipRect;
    private bool _suspended;
    private DateTime _lastTamperReport = DateTime.MinValue;
    private DateTime _lastContainReport = DateTime.MinValue;

    public CompatDisplayEngine(
        ICursorClipper clipper,
        ITakeoverSurface surface,
        Action<string>? log = null,
        Action<string>? onTampered = null)
    {
        _clipper = clipper;
        _surface = surface;
        _log = log ?? (_ => { });
        _onTampered = onTampered;
    }

    public bool IsAvailable => true;

    public async Task EnterTakeoverAsync(TakeoverContext context, CancellationToken cancellationToken = default)
    {
        await _surface.ShowAsync(context.SecondaryScreen, cancellationToken);
        _clipRect = context.PrimaryScreen;
        _suspended = false;
        if (!_clipper.ClipTo(context.PrimaryScreen))
        {
            _log("警告：光标裁剪失败（ClipCursor 未生效）。");
        }
    }

    public void ReassertCursorClip()
    {
        // 过界手势解锁期间不重裁，否则光标会被拉回主屏。
        if (_suspended || _clipRect is null)
        {
            return;
        }

        // 先看当前裁剪是不是还 ours：被别的程序改写/解除时，光标是可以跑到副屏的。
        var current = _clipper.GetCurrentClip();
        if (current is null || !current.Value.Equals(_clipRect.Value))
        {
            ReportTampered(current);
        }

        _clipper.ClipTo(_clipRect.Value);
    }
    /// <summary>
    /// 光标硬约束（高频调用，16ms 一轮）：
    /// 1. 裁剪矩形不对（被清掉/被改写）→ 立刻补上（不走上报路径，避免刷屏）；
    /// 2. 光标已经越出主屏 → 立刻拉回主屏边界内。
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

        var rect = _clipRect.Value;

        // 1) 裁剪补齐（焦点切换 / 外部程序清掉后第一时间恢复）。
        var current = _clipper.GetCurrentClip();
        if (current is null || !current.Value.Equals(rect))
        {
            _clipper.ClipTo(rect);
            ReportTampered(current);
        }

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
        if (_clipRect is not null)
        {
            _clipper.ClipTo(_clipRect.Value);
        }
    }

    public async Task ExitTakeoverAsync(CancellationToken cancellationToken = default)
    {
        _clipper.Release();
        _clipRect = null;
        await _surface.HideAsync(cancellationToken);
    }

    /// <summary>
    /// 裁剪被改写/清空：记日志 + 上报（节流）。
    ///
    /// 分两种情况：
    /// - **被清空**（矩形为空，或被重置为整个虚拟桌面）→ 这是 Windows 切换前台窗口时的默认行为，
    ///   属于正常现象，静默恢复即可，不惊动用户；
    /// - **被改写成别的区域** → 真的有第三方程序在管光标裁剪，要让用户知道。
    /// </summary>
    private void ReportTampered(ScreenRect? current)
    {
        var now = DateTime.UtcNow;
        if (now - _lastTamperReport < TamperReportInterval)
        {
            return;
        }

        var expected = _clipRect;

        // 「被重置为整个虚拟桌面」= Windows 切换前台窗口时的默认行为（良性，静默恢复）。
        // 矩形为空（完全没有裁剪）或被改成别的区域 → 有第三方程序在动手，要让用户知道。
        var clearedByWindows = expected is not null
            && current is not null
            && current.Value.Contains(expected.Value);

        if (clearedByWindows)
        {
            // 不记日志：Windows 每次切前台窗口都会清掉裁剪，记日志等于刷屏。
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
