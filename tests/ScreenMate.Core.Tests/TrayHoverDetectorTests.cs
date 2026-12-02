using ScreenMate.Core.Tray;

namespace ScreenMate.Core.Tests;

/// <summary>
/// 托盘信息区的悬停判定（docs/design/27）。
///
/// <para>这几条是用户直接感知的规则：悬停 500ms 才弹、鼠标扫过不弹、
/// 鼠标移到浮窗上不能收起、离开就收起。</para>
/// </summary>
public class TrayHoverDetectorTests
{
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(500);

    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void 鼠标扫过图标_不足延迟_不弹()
    {
        var detector = new TrayHoverDetector();

        // 刚碰到图标（0ms）
        Assert.Equal(TrayHoverAction.None, detector.Evaluate(true, false, false, T0, Delay));

        // 200ms 时仍在延迟内
        Assert.Equal(TrayHoverAction.None, detector.Evaluate(true, false, false, T0.AddMilliseconds(200), Delay));
    }

    [Fact]
    public void 鼠标停在图标上_满延迟_弹出()
    {
        var detector = new TrayHoverDetector();

        detector.Evaluate(true, false, false, T0, Delay);

        Assert.Equal(TrayHoverAction.Show, detector.Evaluate(true, false, false, T0.AddMilliseconds(500), Delay));
    }

    [Fact]
    public void 鼠标离开图标_浮窗未显示_什么都不做()
    {
        var detector = new TrayHoverDetector();

        detector.Evaluate(true, false, false, T0, Delay);

        Assert.Equal(TrayHoverAction.None, detector.Evaluate(false, false, false, T0.AddMilliseconds(600), Delay));
    }

    [Fact]
    public void 鼠标离开图标_浮窗已显示_收起()
    {
        var detector = new TrayHoverDetector();

        detector.Evaluate(true, false, false, T0, Delay);
        detector.Evaluate(true, false, false, T0.AddMilliseconds(500), Delay);

        Assert.Equal(TrayHoverAction.Hide, detector.Evaluate(false, false, true, T0.AddMilliseconds(600), Delay));
    }

    [Fact]
    public void 鼠标在浮窗上_保持显示()
    {
        var detector = new TrayHoverDetector();

        detector.Evaluate(true, false, false, T0, Delay);
        detector.Evaluate(true, false, false, T0.AddMilliseconds(500), Delay);

        // 鼠标从图标移到浮窗（浮窗在图标上方，不在图标矩形里）
        Assert.Equal(TrayHoverAction.None, detector.Evaluate(false, true, true, T0.AddMilliseconds(600), Delay));
    }

    [Fact]
    public void 浮窗已显示_鼠标回到图标_不重复弹()
    {
        var detector = new TrayHoverDetector();

        detector.Evaluate(true, false, false, T0, Delay);
        detector.Evaluate(true, false, false, T0.AddMilliseconds(500), Delay);

        Assert.Equal(TrayHoverAction.None, detector.Evaluate(true, false, true, T0.AddMilliseconds(600), Delay));
    }

    [Fact]
    public void Reset_清空计时_重新悬停要重新等延迟()
    {
        var detector = new TrayHoverDetector();

        detector.Evaluate(true, false, false, T0, Delay);
        detector.Reset();

        // 计时被清掉 → 即使已经过了 500ms 也不弹
        Assert.Equal(TrayHoverAction.None, detector.Evaluate(true, false, false, T0.AddMilliseconds(500), Delay));
        Assert.Equal(TrayHoverAction.Show, detector.Evaluate(true, false, false, T0.AddMilliseconds(1000), Delay));
    }

    [Fact]
    public void 鼠标在浮窗上_不重新计时()
    {
        var detector = new TrayHoverDetector();

        detector.Evaluate(true, false, false, T0, Delay);
        detector.Evaluate(true, false, false, T0.AddMilliseconds(500), Delay);

        // 鼠标移到浮窗 → 保持
        detector.Evaluate(false, true, true, T0.AddMilliseconds(600), Delay);

        // 回到图标：浮窗本来就开着，不该再触发一次 Show
        Assert.Equal(TrayHoverAction.None, detector.Evaluate(true, false, true, T0.AddMilliseconds(700), Delay));
    }
}
