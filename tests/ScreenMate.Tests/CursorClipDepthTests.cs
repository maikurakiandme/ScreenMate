using ScreenMate.Core.Takeover;

namespace ScreenMate.Tests;

/// <summary>CursorClipDepth 的纯数学（docs/research/09 补测优先级 #2）：取值、置值、不裁判定。</summary>
public class CursorClipDepthTests
{
    private static readonly CursorClipDepth Sample = new(Right: 1, Left: 2, Top: 3, Bottom: 4);

    [Fact]
    public void None_MarksAllEdgesAsUnclipped()
    {
        Assert.True(CursorClipDepth.None.IsNone);
        Assert.All(
            new[] { SeamEdge.Left, SeamEdge.Right, SeamEdge.Top, SeamEdge.Bottom },
            edge => Assert.Equal(-1, CursorClipDepth.None.Get(edge)));
    }

    [Theory]
    [InlineData(SeamEdge.Right, 1)]
    [InlineData(SeamEdge.Left, 2)]
    [InlineData(SeamEdge.Top, 3)]
    [InlineData(SeamEdge.Bottom, 4)]
    public void Get_ReturnsDepthOfRequestedEdge(SeamEdge edge, int expected)
    {
        Assert.Equal(expected, Sample.Get(edge));
    }

    [Theory]
    [InlineData(SeamEdge.None)]
    [InlineData((SeamEdge)42)]
    public void Get_UnknownEdge_ReturnsUnclipped(SeamEdge edge)
    {
        Assert.Equal(-1, Sample.Get(edge));
    }

    [Theory]
    [InlineData(SeamEdge.Right, 0)]
    [InlineData(SeamEdge.Left, 0)]
    [InlineData(SeamEdge.Top, 0)]
    [InlineData(SeamEdge.Bottom, 0)]
    [InlineData(SeamEdge.Right, -1)]
    [InlineData(SeamEdge.Left, 5)]
    public void IsNone_TrueOnlyWhenAllEdgesUnclipped(SeamEdge edge, int depth)
    {
        // 只要有一条边是“要裁”（>= 0）就不是 None。
        var value = CursorClipDepth.None.With(edge, depth);
        Assert.Equal(depth < 0, value.IsNone);
    }

    [Theory]
    [InlineData(SeamEdge.Right)]
    [InlineData(SeamEdge.Left)]
    [InlineData(SeamEdge.Top)]
    [InlineData(SeamEdge.Bottom)]
    public void With_SetsOnlyRequestedEdge(SeamEdge edge)
    {
        var value = Sample.With(edge, 9);

        Assert.Equal(9, value.Get(edge));
        Assert.All(
            new[] { SeamEdge.Left, SeamEdge.Right, SeamEdge.Top, SeamEdge.Bottom }.Where(e => e != edge),
            other => Assert.Equal(Sample.Get(other), value.Get(other)));
    }

    [Fact]
    public void With_UnknownEdge_ReturnsOriginal()
    {
        Assert.Equal(Sample, Sample.With(SeamEdge.None, 9));
        Assert.Equal(Sample, Sample.With((SeamEdge)42, 9));
    }
}
