using ScreenMate.Core.Display;

namespace ScreenMate.Core.Takeover;

/// <summary>
/// 兼容引擎（v1）：光标裁剪 + 置顶容器。跨所有 Windows 版本可用，不改显示拓扑。
/// 局限：窗口仍可能被系统放到副屏 → 由 WindowGuard 兜底搬回（假象而非物理隔离）。
/// </summary>
public sealed class CompatDisplayEngine : IDisplayEngine
{
    /// <summary>被外部改写裁剪时的上报节流：这段时间内最多报一次，避免日志刷屏。</summary>
    private static readonly TimeSpan TamperReportInterval = TimeSpan.FromSeconds(10);

    private readonly ICursorClipper _clipper;
    private readonly ITakeoverSurface _surface;
    private readonly Action<string> _log;
    private readonly Action<string>? _onTampered;
    private ScreenRect? _clipRect;
    private bool _suspended;
    private DateTime _lastTamperReport = DateTime.MinValue;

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

    /// <summary>裁剪被外部程序改写/解除：记日志 + 上报（节流）。</summary>
    private void ReportTampered(ScreenRect? current)
    {
        var now = DateTime.UtcNow;
        if (now - _lastTamperReport < TamperReportInterval)
        {
            return;
        }

        _lastTamperReport = now;
        var detail = current is null ? "已被解除" : $"被改写为 {current.Value}";
        var message = $"检测到外部程序动过光标裁剪（{detail}），已自动恢复裁剪。";
        _log(message);
        _onTampered?.Invoke(message);
    }
}
