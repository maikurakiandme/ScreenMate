using ScreenMate.Core.Takeover;

namespace ScreenMate.Tests;

/// <summary>
/// 接缝内缩的可见性策略（docs/design/35-cursor-visibility-aware-inset.md）。
///
/// 核心命题：**位置内缩量 = 真正会被画到接缝另一侧的那部分墨迹宽度**。
/// 应用接管鼠标并隐藏系统光标时，屏幕上没有光标 → 内缩 = 0 → 主屏接缝处不再有死区。
/// </summary>
public class SeamCursorPolicyTests
{
    private static readonly CursorBoundary.Ink Ink = new(4, 26, 3, 40);

    [Fact]
    public void 光标可见时内缩照旧按形状墨迹()
    {
        var result = SeamCursorPolicy.PositionInk(cursorVisible: true, Ink);

        Assert.Equal(Ink, result);
    }

    [Fact]
    public void 光标不可见时内缩为零_死区消失()
    {
        var result = SeamCursorPolicy.PositionInk(cursorVisible: false, Ink);

        Assert.Equal(0, result.Right);
        Assert.Equal(0, result.Left);
        Assert.Equal(0, result.Up);
        Assert.Equal(0, result.Down);
    }

    [Fact]
    public void 光标不可见且在接缝带内时保持裁剪变体待命()
    {
        Assert.True(SeamCursorPolicy.KeepInstalledVariant(cursorVisible: false, engaged: true));
    }

    [Fact]
    public void 光标可见时不保持变体待命()
    {
        Assert.False(SeamCursorPolicy.KeepInstalledVariant(cursorVisible: true, engaged: true));
    }

    [Fact]
    public void 离开接缝带时不保持变体待命()
    {
        Assert.False(SeamCursorPolicy.KeepInstalledVariant(cursorVisible: false, engaged: false));
    }

    [Fact]
    public void 没有缝时内缩量不变()
    {
        var result = SeamCursorPolicy.ApplyGap(Ink, SeamCursorPolicy.SeamGaps.None);

        Assert.Equal(Ink, result);
    }

    [Fact]
    public void 缝宽等于墨迹时内缩归零_死区消失()
    {
        // 缝宽 26 = 墨迹宽 → 越过接缝的墨迹全部落进缝里 → 不用内缩。
        var result = SeamCursorPolicy.ApplyGap(Ink, new SeamCursorPolicy.SeamGaps(0, 26, 0, 0));

        Assert.Equal(0, result.Right);
        Assert.Equal(Ink.Left, result.Left);
        Assert.Equal(Ink.Up, result.Up);
        Assert.Equal(Ink.Down, result.Down);
    }

    [Fact]
    public void 缝宽小于墨迹时内缩按差值收窄()
    {
        var result = SeamCursorPolicy.ApplyGap(Ink, new SeamCursorPolicy.SeamGaps(0, 10, 0, 0));

        Assert.Equal(16, result.Right);
        Assert.Equal(Ink.Left, result.Left);
    }

    [Fact]
    public void 缝只影响对应方向()
    {
        var result = SeamCursorPolicy.ApplyGap(Ink, new SeamCursorPolicy.SeamGaps(4, 0, 0, 0));

        Assert.Equal(0, result.Left);
        Assert.Equal(Ink.Right, result.Right);
    }
}
