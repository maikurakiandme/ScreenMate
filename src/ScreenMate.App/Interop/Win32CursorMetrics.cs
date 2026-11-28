using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Interop;

/// <summary>
/// 光标度量：读当前光标的**位图尺寸**、**热点**与**墨迹范围**。
///
/// 为什么需要它：<c>ClipCursor</c> 只约束热点位置，光标贴到屏幕边缘时整张位图仍会画到边界外
/// （用户看到的「副屏左边缘一块鼠标大小的光标」）。要知道图像会不会越界，必须知道位图多大、
/// 墨迹在哪里 —— 见 docs/design/14-cursor-software-render.md。
///
/// 尺寸按 **96 DPI 归一化**后返回（记录历史最大值），这样：
/// - 光标形状变化（箭头 ↔ I-beam ↔ 手型）导致尺寸差异时，留白不会突然变小；
/// - 光标在 100% / 200% 缩放的屏之间移动时，归一化后的值一致，引擎再按主屏 DPI 换算回去。
/// </summary>
public sealed class Win32CursorMetrics : ICursorMetricsProvider
{
    /// <summary>归一化基准 DPI（96 = 100% 缩放）。</summary>
    private const int NormalizeDpi = 96;

    /// <summary>采样间隔（毫秒）：光标位图尺寸变化很慢，16ms 的硬约束轮询不必每次都读。</summary>
    private static readonly TimeSpan SampleInterval = TimeSpan.FromMilliseconds(200);

    private readonly Func<int, int, int> _dpiAt;
    private readonly object _gate = new();
    private int _baseWidth;
    private int _baseHeight;
    private int _baseHotspotX;
    private int _baseHotspotY;
    private int _baseInkLeft;
    private int _baseInkRight;
    private int _baseInkUp;
    private int _baseInkDown;
    private CursorMetrics _cached = CursorMetrics.Default;
    private DateTime _lastSample = DateTime.MinValue;

    /// <param name="dpiAt">按坐标返回该点所在显示器的 DPI（取不到返回 96）。</param>
    public Win32CursorMetrics(Func<int, int, int> dpiAt)
    {
        _dpiAt = dpiAt;
    }

    public CursorMetrics GetMetrics()
    {
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            if (_baseWidth > 0 && now - _lastSample < SampleInterval)
            {
                return _cached;
            }

            _lastSample = now;
            Sample();
            return _cached;
        }
    }

    private void Sample()
    {
        var image = SystemCursorReader.ReadCurrent();
        if (image is null)
        {
            // 读不到就沿用上一次的值（宁可留白大一点，也不能突然变小）。
            return;
        }

        var width = image.Width;
        var height = image.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var dpi = 96;
        try
        {
            if (NativeMethods.GetCursorPos(out var position))
            {
                dpi = Math.Max(1, _dpiAt(position.X, position.Y));
            }
        }
        catch (Exception)
        {
            // 拿不到 DPI 就按 96 处理（保守：归一化后尺寸偏大 → 留白偏大 → 不会漏）。
        }

        // 归一化到 96 DPI，并保留历史最大值（形状/位置变化都不会让留白变小）。
        var baseWidth = (int)Math.Ceiling(width * (double)NormalizeDpi / dpi);
        var baseHeight = (int)Math.Ceiling(height * (double)NormalizeDpi / dpi);
        _baseWidth = Math.Max(_baseWidth, baseWidth);
        _baseHeight = Math.Max(_baseHeight, baseHeight);
        _baseHotspotX = image.HotspotX;
        _baseHotspotY = image.HotspotY;

        // 墨迹范围（相对热点的距离）同样归一化，并保留历史最大值。
        _baseInkLeft = Math.Max(_baseInkLeft, Normalize(image.InkLeft, dpi));
        _baseInkRight = Math.Max(_baseInkRight, Normalize(image.InkRight, dpi));
        _baseInkUp = Math.Max(_baseInkUp, Normalize(image.InkUp, dpi));
        _baseInkDown = Math.Max(_baseInkDown, Normalize(image.InkDown, dpi));

        _cached = new CursorMetrics(
            _baseWidth,
            _baseHeight,
            _baseHotspotX,
            _baseHotspotY,
            NormalizeDpi,
            _baseInkLeft,
            _baseInkRight,
            _baseInkUp,
            _baseInkDown);
    }

    private static int Normalize(int length, int dpi)
    {
        if (length <= 0)
        {
            return 0;
        }

        return (int)Math.Ceiling(length * (double)NormalizeDpi / dpi);
    }
}
