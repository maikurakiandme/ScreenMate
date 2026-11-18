using ScreenMate.Core.Display;

namespace ScreenMate.Core.Takeover;

/// <summary>顶层窗口的快照信息。</summary>
public readonly record struct WindowInfo(
    nint Handle,
    int ProcessId,
    ScreenRect Rect,
    bool IsVisible,
    bool IsMinimized,
    bool HasTitle);

/// <summary>顶层窗口枚举（Win32 EnumWindows 的抽象，便于单测）。</summary>
public interface IWindowEnumerator
{
    IReadOnlyList<WindowInfo> EnumerateTopLevelWindows();
}

/// <summary>窗口搬运（Win32 SetWindowPos 的抽象，便于单测）。</summary>
public interface IWindowMover
{
    void Move(nint handle, ScreenRect target);
}

/// <summary>
/// 窗口守卫：把跑到副屏上的窗口搬回主屏，制造「系统只看到一个屏幕」的假象。
/// 覆盖范围：所有可见、非最小化、有标题的顶层窗口（决策：全量）。
/// </summary>
public sealed class WindowGuard
{
    private readonly IDisplayTopology _topology;
    private readonly IWindowEnumerator _enumerator;
    private readonly IWindowMover _mover;
    private readonly int _ownProcessId;
    private readonly Func<nint, bool>? _exempt;

    public WindowGuard(
        IDisplayTopology topology,
        IWindowEnumerator enumerator,
        IWindowMover mover,
        int ownProcessId,
        Func<nint, bool>? exempt = null)
    {
        _topology = topology;
        _enumerator = enumerator;
        _mover = mover;
        _ownProcessId = ownProcessId;
        _exempt = exempt;
    }

    /// <summary>扫描一次并搬运越界窗口，返回搬运数量。</summary>
    public int Sweep()
    {
        var moved = 0;
        foreach (var window in _enumerator.EnumerateTopLevelWindows())
        {
            if (!TryGetMoveTarget(window, out var target))
            {
                continue;
            }

            _mover.Move(window.Handle, target);
            moved++;
        }

        return moved;
    }

    /// <summary>判定某个窗口是否需要搬移，并算出搬移后的目标位置。</summary>
    public bool TryGetMoveTarget(WindowInfo window, out ScreenRect target)
    {
        target = default;
        if (!window.IsVisible || window.IsMinimized || !window.HasTitle)
        {
            return false;
        }

        // 自己进程的窗口（副屏容器）不能搬。
        if (window.ProcessId == _ownProcessId)
        {
            return false;
        }

        // 宿主应用窗口被托管在副屏上，不能搬（否则会被拉回主屏）。
        if (_exempt?.Invoke(window.Handle) == true)
        {
            return false;
        }

        ScreenRect? hit = null;
        foreach (var screen in _topology.SecondaryScreens)
        {
            // 只搬「真正搬到副屏上」的窗口：重叠面积要过半。
            // 只是探出几像素的窗口（宽度超过主屏的常见情况）不动它。
            if (window.Rect.IsMostlyOn(screen.Rect))
            {
                hit = screen.Rect;
                break;
            }
        }

        if (hit is null)
        {
            return false;
        }

        target = ComputeTarget(window.Rect, _topology.Primary, hit.Value);
        return true;
    }

    /// <summary>
    /// 目标位置：保留窗口相对副屏左边缘的横向偏移，映射到主屏内并钳制回主屏范围。
    /// </summary>
    public static ScreenRect ComputeTarget(ScreenRect window, ScreenRect primary, ScreenRect secondary)
    {
        var width = Math.Min(window.Width, primary.Width);
        var height = window.Height;

        var offset = window.X - secondary.X;
        var x = primary.X + Math.Clamp(offset, 0, Math.Max(0, primary.Width - width));

        var y = window.Y;
        if (height >= primary.Height)
        {
            y = primary.Y;
        }
        else
        {
            y = Math.Clamp(y, primary.Y, primary.Bottom - height);
        }

        return new ScreenRect(x, y, width, height);
    }
}
