using ScreenMate.Core.Display;

namespace ScreenMate.Core.Takeover;

/// <summary>
/// 兼容引擎（v1）：光标裁剪 + 置顶容器。跨所有 Windows 版本可用，不改显示拓扑。
/// 局限：窗口仍可能被系统放到副屏 → 由 WindowGuard 兜底搬回（假象而非物理隔离）。
/// </summary>
public sealed class CompatDisplayEngine : IDisplayEngine
{
    private readonly ICursorClipper _clipper;
    private readonly ITakeoverSurface _surface;
    private readonly Action<string> _log;
    private ScreenRect? _clipRect;
    private bool _suspended;

    public CompatDisplayEngine(ICursorClipper clipper, ITakeoverSurface surface, Action<string>? log = null)
    {
        _clipper = clipper;
        _surface = surface;
        _log = log ?? (_ => { });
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
}
