using ScreenMate.Core.Display;

namespace ScreenMate.Core.Takeover;

/// <summary>
/// 光标可活动矩形的计算。
///
/// 问题（docs/design/13-cursor-boundary-and-layout.md）：<c>ClipCursor</c> 只约束热点位置，
/// 热点贴到主屏边缘时，光标**位图**仍会画到隔壁显示器上（用户看到的「副屏左边缘一块鼠标大小的光标」）。
/// 位置类防护（看门狗 / 焦点钩子 / 16ms 硬约束）全都管不到这一层。
///
/// 修法：把裁剪矩形本身在「与其它显示器相邻的边」上按光标图像尺寸内缩，
/// 保证「热点 + 位图」整体仍在主屏内。
///
/// 判定用几何而不是「相邻」这种模糊说法：把光标在最坏情况下（热点在角落）的溢出矩形
/// 与每块其它显示器求交，相交才说明这条边需要内缩。斜着摆的屏、隔了一段距离的屏都不算。
/// </summary>
public static class CursorConfinement
{
    /// <summary>默认 DPI（96 = 100% 缩放）。</summary>
    public const int DefaultDpi = 96;

    /// <summary>把在 fromDpi 下测得的长度换算到 toDpi（向上取整，宁可多留也不漏）。</summary>
    public static int ScaleLength(int length, int fromDpi, int toDpi)
    {
        if (length <= 0)
        {
            return 0;
        }

        if (fromDpi <= 0 || toDpi <= 0 || fromDpi == toDpi)
        {
            return length;
        }

        return (int)Math.Ceiling(length * (double)toDpi / fromDpi);
    }

    /// <summary>
    /// 计算光标可活动矩形 = 主屏矩形在相邻边上的内缩结果。
    /// </summary>
    /// <param name="primary">主屏矩形（物理像素）。</param>
    /// <param name="others">其它显示器（不含主屏自身）。</param>
    /// <param name="metrics">当前光标度量（位图尺寸 + 所在显示器 DPI）。</param>
    /// <param name="primaryDpi">主屏 DPI（光标按主屏 DPI 绘制，内缩量按它换算）。</param>
    public static ScreenRect Compute(
        ScreenRect primary,
        IReadOnlyList<MonitorBounds> others,
        CursorMetrics metrics,
        int primaryDpi)
    {
        if (primary.IsEmpty)
        {
            return primary;
        }

        var width = ScaleLength(metrics.Width, metrics.Dpi, primaryDpi);
        var height = ScaleLength(metrics.Height, metrics.Dpi, primaryDpi);
        if (width <= 0 || height <= 0)
        {
            return primary;
        }

        var left = primary.X;
        var top = primary.Y;
        var right = primary.Right;
        var bottom = primary.Bottom;

        // 光标在最坏情况（热点贴着角落）下的四个溢出区。
        var rightSpill = new ScreenRect(primary.Right, primary.Y - height, width, primary.Height + (2 * height));
        var leftSpill = new ScreenRect(primary.X - width, primary.Y - height, width, primary.Height + (2 * height));
        var bottomSpill = new ScreenRect(primary.X - width, primary.Bottom, primary.Width + (2 * width), height);
        var topSpill = new ScreenRect(primary.X - width, primary.Y - height, primary.Width + (2 * width), height);

        foreach (var other in others ?? Array.Empty<MonitorBounds>())
        {
            var rect = other.Rect;
            if (rect.IsEmpty)
            {
                continue;
            }

            // 溢出区与这块屏有交集 → 这条边必须内缩，否则光标图像会画到它上面。
            if (rightSpill.IntersectsWith(rect))
            {
                right = Math.Min(right, primary.Right - width);
            }

            if (leftSpill.IntersectsWith(rect))
            {
                left = Math.Max(left, primary.X + width);
            }

            if (bottomSpill.IntersectsWith(rect))
            {
                bottom = Math.Min(bottom, primary.Bottom - height);
            }

            if (topSpill.IntersectsWith(rect))
            {
                top = Math.Max(top, primary.Y + height);
            }
        }

        return new ScreenRect(left, top, right - left, bottom - top);
    }
}
