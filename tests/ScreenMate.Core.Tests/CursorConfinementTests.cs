using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Tests;

/// <summary>
/// 光标可活动矩形的计算（docs/design/13-cursor-boundary-and-layout.md）。
///
/// 核心命题：光标**位置**被裁住还不够，光标**位图**也会画到边界外；
/// 必须在与其它显示器相邻的边上，按光标图像尺寸内缩裁剪矩形。
/// </summary>
public class CursorConfinementTests
{
    private static ScreenRect Primary => new(0, 0, 2880, 1800);

    private static CursorMetrics Arrow96 => new(32, 32, 0, 0, 96);

    /// <summary>200% 缩放：位图 64×64 物理像素（归一化后仍是 32×32 @96）。</summary>
    private static CursorMetrics Arrow200 => new(64, 64, 0, 0, 192);

    [Fact]
    public void 没有其它显示器时不做内缩()
    {
        var rect = CursorConfinement.Compute(Primary, Array.Empty<MonitorBounds>(), Arrow96, 96);

        Assert.Equal(Primary, rect);
    }

    [Fact]
    public void 副屏在右边时只内缩右边()
    {
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 0, 2560, 1080), 96) };

        var rect = CursorConfinement.Compute(Primary, others, Arrow96, 96);

        Assert.Equal(2880 - 32, rect.Right);
        Assert.Equal(Primary.X, rect.X);
        Assert.Equal(Primary.Y, rect.Y);
        Assert.Equal(Primary.Bottom, rect.Bottom);
    }

    [Fact]
    public void 副屏在左边时只内缩左边()
    {
        var others = new[] { new MonitorBounds(new ScreenRect(-2560, 0, 2560, 1080), 96) };

        var rect = CursorConfinement.Compute(Primary, others, Arrow96, 96);

        Assert.Equal(32, rect.X);
        Assert.Equal(Primary.Right, rect.Right);
    }

    [Fact]
    public void 副屏在上方时只内缩上边()
    {
        var others = new[] { new MonitorBounds(new ScreenRect(0, -1080, 2880, 1080), 96) };

        var rect = CursorConfinement.Compute(Primary, others, Arrow96, 96);

        Assert.Equal(32, rect.Y);
        Assert.Equal(Primary.Bottom, rect.Bottom);
    }

    [Fact]
    public void 副屏在下方时只内缩下边()
    {
        var others = new[] { new MonitorBounds(new ScreenRect(0, 1800, 2880, 1080), 96) };

        var rect = CursorConfinement.Compute(Primary, others, Arrow96, 96);

        Assert.Equal(1800 - 32, rect.Bottom);
        Assert.Equal(Primary.Top(), rect.Y);
    }

    [Fact]
    public void 斜着摆的副屏在角落仍会触发内缩()
    {
        // 右下方斜着放：光标停在主屏右下角时，位图有一角正好落在那块屏上 → 右边必须内缩。
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 1800, 1280, 720), 96) };

        var rect = CursorConfinement.Compute(Primary, others, Arrow96, 96);

        Assert.Equal(2880 - 32, rect.Right);
    }

    [Fact]
    public void 斜着摆且离得远的副屏不触发内缩()
    {
        // 右下方斜着放、且离主屏足够远：位图（32px）够不到它。
        var others = new[] { new MonitorBounds(new ScreenRect(3400, 1800, 1280, 720), 96) };

        var rect = CursorConfinement.Compute(Primary, others, Arrow96, 96);

        Assert.Equal(Primary, rect);
    }

    [Fact]
    public void 隔着空隙的副屏不触发内缩()
    {
        // 右边但中间空了 200px：光标位图（32px）够不到它。
        var others = new[] { new MonitorBounds(new ScreenRect(3080, 0, 1280, 720), 96) };

        var rect = CursorConfinement.Compute(Primary, others, Arrow96, 96);

        Assert.Equal(Primary, rect);
    }

    [Fact]
    public void 高缩放主屏按主屏DPI内缩()
    {
        // 主屏 200%，光标位图 64×64 物理像素 → 内缩 64px。
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 0, 2560, 1080), 96) };

        var rect = CursorConfinement.Compute(Primary, others, Arrow200, 192);

        Assert.Equal(2880 - 64, rect.Right);
    }

    [Fact]
    public void 归一化度量按主屏DPI换算()
    {
        // 提供方给的是 96 DPI 归一化值（32×32），主屏 200% → 内缩 64px。
        var others = new[] { new MonitorBounds(new ScreenRect(2880, 0, 2560, 1080), 96) };

        var rect = CursorConfinement.Compute(Primary, others, Arrow96, 192);

        Assert.Equal(2880 - 64, rect.Right);
    }

    [Fact]
    public void 上下左右都有屏时四边都内缩()
    {
        var others = new[]
        {
            new MonitorBounds(new ScreenRect(2880, 0, 2560, 1080), 96),
            new MonitorBounds(new ScreenRect(-2560, 0, 2560, 1080), 96),
            new MonitorBounds(new ScreenRect(0, -1080, 2880, 1080), 96),
            new MonitorBounds(new ScreenRect(0, 1800, 2880, 1080), 96),
        };

        var rect = CursorConfinement.Compute(Primary, others, Arrow96, 96);

        Assert.Equal(32, rect.X);
        Assert.Equal(32, rect.Y);
        Assert.Equal(2880 - 32, rect.Right);
        Assert.Equal(1800 - 32, rect.Bottom);
    }

    [Fact]
    public void 屏幕太小导致内缩过头时结果为空()
    {
        // 主屏只有 20px 宽，光标 32px → 内缩后没有可用区域（调用方需要处理这种情况）。
        var tiny = new ScreenRect(0, 0, 20, 20);
        var others = new[] { new MonitorBounds(new ScreenRect(20, 0, 800, 600), 96) };

        var rect = CursorConfinement.Compute(tiny, others, Arrow96, 96);

        Assert.True(rect.IsEmpty);
    }

    [Theory]
    [InlineData(32, 96, 96, 32)]
    [InlineData(64, 192, 96, 32)]
    [InlineData(32, 96, 192, 64)]
    [InlineData(0, 96, 192, 0)]
    public void 尺寸换算(int length, int from, int to, int expected)
    {
        Assert.Equal(expected, CursorConfinement.ScaleLength(length, from, to));
    }
}

internal static class ScreenRectTestExtensions
{
    public static int Top(this ScreenRect rect) => rect.Y;
}
