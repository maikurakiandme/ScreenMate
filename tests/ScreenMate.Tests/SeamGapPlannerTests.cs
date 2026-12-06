using ScreenMate.Core.Display;

namespace ScreenMate.Tests;

/// <summary>
/// 虚拟接缝（空洞）计划器（docs/design/34-virtual-seam-gap.md）。
///
/// 核心命题：光标碎片要落在**不属于任何显示器矩形**的空洞里 → 谁也看不见；
/// 而空洞必须由「把光标不该出现的那块屏挪开」造出来（挪主屏无效，空洞会落进主屏自己矩形里）。
/// </summary>
public class SeamGapPlannerTests
{
    private static readonly ScreenRect Primary = new(0, 0, 2880, 1800);

    private static SeamGapMonitor Monitor(string id, ScreenRect rect) => new(id, rect);

    [Fact]
    public void 紧贴右侧的副屏需要空洞并被右移()
    {
        var secondary = Monitor("D2", new ScreenRect(2880, 381, 2560, 1080));

        var plan = SeamGapPlanner.PlanOpenGap(Primary, new[] { secondary }, 48);

        var seam = Assert.Single(plan.Seams);
        Assert.Equal(SeamSide.Right, seam.Side);
        Assert.Equal(0, seam.Gap);
        Assert.Equal(1080, seam.Overlap);
        Assert.True(seam.NeedsGap);

        var move = Assert.Single(plan.Moves);
        Assert.Equal("D2", move.DeviceId);
        Assert.Equal(new ScreenRect(2928, 381, 2560, 1080), move.To);
        Assert.Equal(secondary.Rect, move.From);
    }

    [Fact]
    public void 斜着摆不重叠不算接缝不动任何屏()
    {
        // 副屏在右下角，纵向与主屏不重叠 → 光标根本跨不过去 → 不需要空洞。
        var secondary = Monitor("D2", new ScreenRect(2880, 1900, 2560, 1080));

        var plan = SeamGapPlanner.PlanOpenGap(Primary, new[] { secondary }, 48);

        Assert.Empty(plan.Seams);
        Assert.Empty(plan.Moves);
    }

    [Fact]
    public void 用户已有的空洞不动()
    {
        // 用户自己留了 100px 间隙 → 那是用户的布局选择，不碰。
        var secondary = Monitor("D2", new ScreenRect(2980, 381, 2560, 1080));

        var plan = SeamGapPlanner.PlanOpenGap(Primary, new[] { secondary }, 48);

        var seam = Assert.Single(plan.Seams);
        Assert.Equal(100, seam.Gap);
        Assert.False(seam.NeedsGap);
        Assert.Empty(plan.Moves);
        Assert.True(plan.IsGapInPlace);
    }

    [Fact]
    public void 合拢空洞把屏移回贴紧()
    {
        var secondary = Monitor("D2", new ScreenRect(2928, 381, 2560, 1080));

        var plan = SeamGapPlanner.PlanCloseGap(Primary, new[] { secondary });

        var move = Assert.Single(plan.Moves);
        Assert.Equal(new ScreenRect(2880, 381, 2560, 1080), move.To);
    }

    [Fact]
    public void 左侧副屏向左让开()
    {
        var primary = new ScreenRect(2880, 0, 2880, 1800);
        var secondary = Monitor("D2", new ScreenRect(0, 381, 2880, 1080));

        var plan = SeamGapPlanner.PlanOpenGap(primary, new[] { secondary }, 48);

        var move = Assert.Single(plan.Moves);
        Assert.Equal(new ScreenRect(-48, 381, 2880, 1080), move.To);
    }

    [Fact]
    public void 下方副屏向下让开()
    {
        var secondary = Monitor("D2", new ScreenRect(0, 1800, 2880, 1080));

        var plan = SeamGapPlanner.PlanOpenGap(Primary, new[] { secondary }, 48);

        var move = Assert.Single(plan.Moves);
        Assert.Equal(new ScreenRect(0, 1848, 2880, 1080), move.To);
    }

    [Fact]
    public void 同一侧更远的屏一起挪以保持相对布局()
    {
        var secondary = Monitor("D2", new ScreenRect(2880, 381, 2560, 1080));
        var third = Monitor("D3", new ScreenRect(5440, 381, 1920, 1080));

        var plan = SeamGapPlanner.PlanOpenGap(Primary, new[] { secondary, third }, 48);

        Assert.Equal(2, plan.Moves.Count);
        Assert.Equal(new ScreenRect(2928, 381, 2560, 1080), plan.Moves[0].To);
        Assert.Equal(new ScreenRect(5488, 381, 1920, 1080), plan.Moves[1].To);
    }

    [Fact]
    public void 空洞宽度达标才算到位()
    {
        var secondary = Monitor("D2", new ScreenRect(2880, 381, 2560, 1080));

        var opened = SeamGapPlanner.PlanOpenGap(Primary, new[] { secondary }, 48);
        Assert.True(opened.HasMoves);

        var inPlace = new[] { Monitor("D2", new ScreenRect(2928, 381, 2560, 1080)) };
        var plan = SeamGapPlanner.PlanOpenGap(Primary, inPlace, 48);

        Assert.False(plan.HasMoves);
        Assert.True(plan.IsGapInPlace);
        Assert.True(plan.MeetsWidth(48));
        Assert.False(plan.MeetsWidth(64));
    }

    [Fact]
    public void 分类给出分离轴距离与重叠长度()
    {
        var (side, distance, overlap) = SeamGapPlanner.Classify(
            Primary,
            new ScreenRect(2880, 381, 2560, 1080));

        Assert.Equal(SeamSide.Right, side);
        Assert.Equal(0, distance);
        Assert.Equal(1080, overlap);
    }

    [Fact]
    public void 分离但有间隙时距离就是间隙宽度()
    {
        var (side, distance, overlap) = SeamGapPlanner.Classify(
            Primary,
            new ScreenRect(3000, 381, 2560, 1080));

        Assert.Equal(SeamSide.Right, side);
        Assert.Equal(120, distance);
        Assert.Equal(1080, overlap);
    }
}
