using ScreenMate.Core.Tray;

namespace ScreenMate.Tests;

/// <summary>
/// 托盘图标形状（Core/Tray/TrayIconShape）：
/// 形状与应用图标同一套轮廓（tools/make-icons.ps1），按尺寸分档。
/// 这里断言**结构与不变式**（部件顺序、负空间、边界、分档）——
/// 改了几何却没同步另一处（或把细节画回小尺寸）会在这里红。
/// </summary>
public class TrayIconShapeTests
{
    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void Build_FillPartsStayInsideFrame(int size)
    {
        var parts = TrayIconShape.Build(size);

        Assert.NotEmpty(parts);
        foreach (var part in parts.Where(p => p.Kind == TrayIconPartKind.Fill))
        {
            Assert.NotEmpty(part.Points);
            foreach (var point in part.Points)
            {
                // 抗锯齿需要形状贴到画布边缘：允许 0..size，禁止越界。
                Assert.InRange(point.X, 0, size);
                Assert.InRange(point.Y, 0, size);
            }
        }
    }

    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void Build_ErasePartsOnlyOverhangSlightly(int size)
    {
        // 擦除部件（负空间）故意包住主屏一圈，会探出画布一点（渲染时自然裁掉）；
        // 但不允许野几何 —— 整体只许外探半个画布。
        foreach (var part in TrayIconShape.Build(size))
        {
            foreach (var point in part.Points)
            {
                Assert.InRange(point.X, -size / 2.0, size * 1.5);
                Assert.InRange(point.Y, -size / 2.0, size * 1.5);
            }
        }
    }

    [Theory]
    [InlineData(16, 2)] // 负空间 + 1 条横条
    [InlineData(20, 5)] // 负空间 + 2 只眼 + 2 条横条
    [InlineData(24, 5)]
    [InlineData(32, 5)]
    public void Build_EraseClosedPartCountFollowsSizeLevel(int size, int expected)
    {
        var parts = TrayIconShape.Build(size);
        var eraseClosed = parts.Count(p => p.Kind == TrayIconPartKind.Erase && p.Closed);

        Assert.Equal(expected, eraseClosed);
    }

    [Fact]
    public void Build_SmallestSizeDropsEyesAndKeepsOneBar()
    {
        // 16px：笑弧（唯一开放部件）+ 负空间 + 1 条横条；眼睛在这个尺寸下就是噪点。
        var parts = TrayIconShape.Build(16);

        Assert.Equal(5, parts.Count); // 副屏填充 + 负空间 + 主屏填充 + 横条 + 笑弧
        Assert.Single(parts, p => !p.Closed);
    }

    [Fact]
    public void Build_LargestSizeKeepsEyesAndTwoBars()
    {
        var parts = TrayIconShape.Build(32);

        // 副屏 + 主屏两块填充；负空间 + 2 只眼 + 2 条横条四块擦除；笑弧开放。
        Assert.Equal(2, parts.Count(p => p.Kind == TrayIconPartKind.Fill));
        Assert.Equal(5, parts.Count(p => p.Kind == TrayIconPartKind.Erase && p.Closed));
        Assert.Single(parts, p => !p.Closed);
    }

    [Fact]
    public void Build_SmileIsOpenStrokeWithWidth()
    {
        foreach (var size in new[] { 16, 20, 24, 32 })
        {
            var smile = Assert.Single(TrayIconShape.Build(size), p => !p.Closed);
            Assert.Equal(TrayIconPartKind.Erase, smile.Kind);

            // 换算到实际像素后 ≥ 1.2px：单色图标的擦除描边再细会糊成灰影。
            Assert.True(smile.StrokeWidth >= size * 0.03, $"{size}px 的笑弧描边太细：{smile.StrokeWidth:0.##}");
        }
    }

    [Fact]
    public void Build_DrawOrderIsBackScreen_NegativeSpace_Face_FrontScreen_Bars()
    {
        var parts = TrayIconShape.Build(32);

        // 顺序敏感：负空间必须在主屏填充之前擦（它覆盖主屏自身范围），
        // 主屏填充必须在负空间之后（否则把自己也擦掉）。
        Assert.Equal(TrayIconPartKind.Fill, parts[0].Kind);
        Assert.True(parts[1].Closed);
        Assert.Equal(TrayIconPartKind.Erase, parts[1].Kind);

        var frontFill = parts.Where(p => p.Kind == TrayIconPartKind.Fill).Last();
        var frontIndex = parts.ToList().IndexOf(frontFill);
        Assert.All(parts.Skip(frontIndex + 1), p => Assert.Equal(TrayIconPartKind.Erase, p.Kind));

        // 负空间在主屏填充之前。
        Assert.True(parts.ToList().IndexOf(parts[1]) < frontIndex);
    }

    [Fact]
    public void Build_BackScreenIsTopRight_FrontScreenIsBottomLeft()
    {
        var parts = TrayIconShape.Build(32);
        var fills = parts.Where(p => p.Kind == TrayIconPartKind.Fill).ToList();

        // 第一块填充是副屏（更靠上），第二块是主屏（更靠下）。
        double CentroidY(TrayIconPart p) => p.Points.Average(pt => pt.Y);
        Assert.True(CentroidY(fills[0]) < CentroidY(fills[1]), "副屏应在主屏上方");

        double CentroidX(TrayIconPart p) => p.Points.Average(pt => pt.X);
        Assert.True(CentroidX(fills[0]) > CentroidX(fills[1]), "副屏应在主屏右侧");
    }

    [Fact]
    public void Build_FaceLivesInExposedAreaOfBackScreen()
    {
        var parts = TrayIconShape.Build(32);
        var smile = Assert.Single(parts, p => !p.Closed);

        // 笑弧在副屏露出的右上区域。
        double CentroidX(TrayIconPart p) => p.Points.Average(pt => pt.X);
        double CentroidY(TrayIconPart p) => p.Points.Average(pt => pt.Y);
        Assert.True(CentroidX(smile) > 32 * 0.5, "笑弧偏右");
        Assert.True(CentroidY(smile) < 32 * 0.5, "笑弧偏上");
    }

    [Fact]
    public void Build_RejectsNonPositiveSize()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TrayIconShape.Build(0));
    }
}
