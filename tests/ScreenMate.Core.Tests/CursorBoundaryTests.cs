using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Tests;

/// <summary>
/// 光标边界几何（docs/design/14-cursor-boundary-and-layout-fix.md）。
///
/// 核心命题：
/// - <c>ClipCursor</c> 只约束**热点位置**，光标**位图**照样会画到边界外；
/// - 「热点精确到屏幕边缘」与「图像绝不越界」二选一（系统光标不是我们能管的）；
/// - 保守模式用**墨迹范围**内缩（不是位图框），间隙刚好够用。
/// </summary>
public class CursorBoundaryTests
{
    private static ScreenRect Primary => new(0, 0, 2880, 1800);

    /// <summary>100% 缩放的箭头：位图 32×32，墨迹在热点右侧 12px、下方 19px。</summary>
    private static CursorMetrics Arrow96 => new(32, 32, 0, 0, 96, InkRight: 12, InkDown: 19);

    /// <summary>200% 缩放：位图 64×64 物理像素（归一化后仍是 32×32 @96）。</summary>
    private static CursorMetrics Arrow200 => new(64, 64, 0, 0, 192, InkRight: 24, InkDown: 38);

    [Fact]
    public void 没有其它显示器时不做内缩()
    {
        var rect = CursorBoundary.ComputeInsetRect(Primary, Array.Empty<MonitorBounds>(), Arrow96, 96);

        Assert.Equal(Primary, rect);
    }

    [Fact]
    public void 副屏在右边时只内缩右边()
    {
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 0, 2560, 1080), 96) };

        var rect = CursorBoundary.ComputeInsetRect(Primary, others, Arrow96, 96);

        // 内缩量 = 墨迹宽度（12），不是位图框（32）。
        Assert.Equal(2880 - 12, rect.Right);
        Assert.Equal(Primary.X, rect.X);
        Assert.Equal(Primary.Y, rect.Y);
        Assert.Equal(Primary.Bottom, rect.Bottom);
    }

    [Fact]
    public void 副屏在左边时只内缩左边()
    {
        var others = new[] { new MonitorBounds(new ScreenRect(-2560, 0, 2560, 1080), 96) };

        var rect = CursorBoundary.ComputeInsetRect(Primary, others, Arrow96, 96);

        Assert.Equal(Primary.Right, rect.Right);
        Assert.Equal(Primary.X, rect.X);
    }

    [Fact]
    public void 副屏在上方时只内缩上边()
    {
        var others = new[] { new MonitorBounds(new ScreenRect(0, -1080, 2880, 1080), 96) };

        var rect = CursorBoundary.ComputeInsetRect(Primary, others, Arrow96, 96);

        Assert.Equal(Primary.Bottom, rect.Bottom);
        Assert.Equal(Primary.Y, rect.Y);
    }

    [Fact]
    public void 副屏在下方时只内缩下边()
    {
        var others = new[] { new MonitorBounds(new ScreenRect(0, 1800, 2880, 1080), 96) };

        var rect = CursorBoundary.ComputeInsetRect(Primary, others, Arrow96, 96);

        Assert.Equal(1800 - 19, rect.Bottom);
        Assert.Equal(Primary.Y, rect.Y);
    }

    [Fact]
    public void 斜着摆的副屏在角落仍会触发内缩()
    {
        // 右下方斜着放：光标停在主屏右下角时，位图有一角正好落在那块屏上 → 右边必须内缩。
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 1800, 1280, 720), 96) };

        var rect = CursorBoundary.ComputeInsetRect(Primary, others, Arrow96, 96);

        Assert.Equal(2880 - 12, rect.Right);
    }

    [Fact]
    public void 斜着摆且离得远的副屏不触发内缩()
    {
        // 右下方斜着放、且离主屏足够远：光标墨迹（12px）够不到它。
        var others = new[] { new MonitorBounds(new ScreenRect(3400, 1800, 1280, 720), 96) };

        var rect = CursorBoundary.ComputeInsetRect(Primary, others, Arrow96, 96);

        Assert.Equal(Primary, rect);
    }

    [Fact]
    public void 隔着空隙的副屏不触发内缩()
    {
        // 右边但中间空了 200px：光标墨迹（12px）够不到它。
        var others = new[] { new MonitorBounds(new ScreenRect(3080, 0, 1280, 720), 96) };

        var rect = CursorBoundary.ComputeInsetRect(Primary, others, Arrow96, 96);

        Assert.Equal(Primary, rect);
    }

    [Fact]
    public void 高缩放主屏按主屏DPI内缩()
    {
        // 主屏 200%，墨迹 24 物理像素 → 归一化后 12 @96，再换算回 200% = 24。
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 0, 2560, 1080), 96) };

        var rect = CursorBoundary.ComputeInsetRect(Primary, others, Arrow200, 192);

        Assert.Equal(2880 - 24, rect.Right);
    }

    [Fact]
    public void 归一化度量按主屏DPI换算()
    {
        // 提供方给的是 96 DPI 归一化值（墨迹 12px），主屏 200% → 内缩 24px。
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 0, 2560, 1080), 96) };

        var rect = CursorBoundary.ComputeInsetRect(Primary, others, Arrow96, 192);

        Assert.Equal(2880 - 24, rect.Right);
    }

    [Fact]
    public void 拿不到墨迹信息时按位图框保守估算()
    {
        // 只有尺寸没有墨迹 → 用位图框（比墨迹大，间隙更宽，绝不漏）。
        var metrics = new CursorMetrics(32, 32, 0, 0, 96);
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 0, 2560, 1080), 96) };

        var rect = CursorBoundary.ComputeInsetRect(Primary, others, metrics, 96);

        Assert.Equal(2880 - 32, rect.Right);
    }

    [Fact]
    public void 屏幕太小导致内缩过头时结果为空()
    {
        // 主屏只有 8px 宽，光标墨迹 12px → 内缩后没有可用区域（调用方需要处理这种情况）。
        var tiny = new ScreenRect(0, 0, 8, 8);
        var others = new[] { new MonitorBounds(new ScreenRect(8, 0, 800, 600), 96) };

        var rect = CursorBoundary.ComputeInsetRect(tiny, others, Arrow96, 96);

        Assert.True(rect.IsEmpty);
    }

    [Theory]
    [InlineData(32, 96, 96, 32)]
    [InlineData(64, 192, 96, 32)]
    [InlineData(32, 96, 192, 64)]
    [InlineData(0, 96, 192, 0)]
    public void 尺寸换算(int length, int from, int to, int expected)
    {
        Assert.Equal(expected, CursorBoundary.ScaleLength(length, from, to));
    }
}
