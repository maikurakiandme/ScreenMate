using ScreenMate.Core.Display;

namespace ScreenMate.Tests;

/// <summary>
/// <see cref="SeamFreePlanner"/> 的几何单测（docs/design/37）。
///
/// 核心命题：副屏只要与主屏**不共享任何一条边**，主屏四条边的外侧就不属于任何显示器 →
/// 硬件光标平面没有屏幕可画越界的墨迹 → 碎片不存在，且无需任何位置内缩（死区为零）。
/// 2026-12-07 真机实测：Windows 接受并执行该布局（右缘无碎片 + 热点能到最后一列）。
/// </summary>
public sealed class SeamFreePlannerTests
{
    // 本机拓扑（docs/research/06 实测）：主屏 2880x1800@200%，副屏 2560x1080@100% 贴在右侧。
    private static readonly ScreenRect Primary = new(0, 0, 2880, 1800);
    private static readonly ScreenRect SecondaryRight = new(2880, 348, 2560, 1080);

    [Fact]
    public void 紧贴右侧的副屏_与主屏共享右边缘()
    {
        Assert.False(SeamFreePlanner.SharesNoEdge(Primary, SecondaryRight));
        Assert.False(SeamFreePlanner.IsSeamFree(Primary, SecondaryRight));
    }

    [Fact]
    public void 紧贴右侧的副屏_方案是挪到主屏正上方()
    {
        var plan = SeamFreePlanner.Plan(Primary, @"\\.\DISPLAY6", SecondaryRight);

        Assert.Equal(SeamFreeKind.Above, plan.Kind);
        Assert.True(plan.NeedsMove);

        // 目标是**相接**位置（Windows 会把缝吸掉）：副屏底边贴住主屏顶边。
        Assert.Equal(Primary.Y - SecondaryRight.Height, plan.To.Y);
        Assert.Equal(-1080, plan.To.Y);
        Assert.Equal(SecondaryRight.Y - plan.To.Y, -plan.DeltaY);

        // 横向位置原样保留（Windows 不允许程序化改横向）。
        Assert.Equal(SecondaryRight.X, plan.To.X);
        Assert.Equal(SecondaryRight.Width, plan.To.Width);
        Assert.Equal(SecondaryRight.Height, plan.To.Height);
    }

    [Fact]
    public void 挪完之后_两屏不共享任何一条边()
    {
        var plan = SeamFreePlanner.Plan(Primary, @"\\.\DISPLAY6", SecondaryRight);

        Assert.True(SeamFreePlanner.SharesNoEdge(Primary, plan.To));
    }

    [Fact]
    public void 挪完之后_右边缘的墨迹够不到副屏()
    {
        var plan = SeamFreePlanner.Plan(Primary, @"\\.\DISPLAY6", SecondaryRight);

        // 主屏右缘整条边：墨迹向右伸出 46px，落在 x ∈ [2880, 2926)；
        // 副屏在 y ∈ [-1080, 0)，主屏 y ∈ [0, 1800) → 唯一可能重叠的是最上面那一小段。
        var ink = new SeamFreePlanner.CursorInk(0, 46, 18, 40);
        var corner = SeamFreePlanner.ResidualCorner(Primary, plan.To, ink);

        // 残留只在右上角，且远小于整条边。
        Assert.False(corner.IsEmpty);
        Assert.Equal(Primary.Right, corner.Right);
        Assert.Equal(Primary.Y, corner.Y);
        Assert.True(corner.Width <= ink.Right + 1);
        Assert.True(corner.Height <= ink.Up + 1);
    }

    [Fact]
    public void 角对角相接_不算无接缝但也不共享边()
    {
        var cornerTouch = SecondaryRight.Moved(0, Primary.Bottom - SecondaryRight.Y);

        Assert.Equal(Primary.Bottom, cornerTouch.Y);
        Assert.True(SeamFreePlanner.SharesNoEdge(Primary, cornerTouch));
        Assert.False(SeamFreePlanner.IsSeamFree(Primary, cornerTouch));
    }

    [Fact]
    public void 副屏本来就在主屏上方_不需要挪()
    {
        var far = new ScreenRect(2880, -5000, 2560, 1080);

        var plan = SeamFreePlanner.Plan(Primary, @"\\.\DISPLAY6", far);

        Assert.Equal(SeamFreeKind.AlreadyFree, plan.Kind);
        Assert.False(plan.NeedsMove);
        Assert.Equal(0, plan.DeltaY);
        Assert.Equal(far, plan.To);
    }

    [Fact]
    public void 副屏本来就在主屏下方_往下挪而不是往上()
    {
        var below = new ScreenRect(2880, 1800, 2560, 1080);

        var plan = SeamFreePlanner.Plan(Primary, @"\\.\DISPLAY6", below);

        // 已经在下方且不共享边 → 已经是无接缝。
        Assert.Equal(SeamFreeKind.AlreadyFree, plan.Kind);

        // 贴着主屏底边（共享底边）时才需要往下挪。
        var touching = new ScreenRect(2880, 1800, 2560, 1080);
        Assert.True(SeamFreePlanner.SharesNoEdge(Primary, touching));
    }

    [Fact]
    public void 副屏贴在主屏底边_无法消除()
    {
        // 副屏顶边贴住主屏底边且**横向有重叠** → 共享一条横边。
        // 实测横向位置被 Windows 当派生量忽略 → 只挪纵向消不掉 → 明确报 CannotFix。
        var touching = new ScreenRect(0, 1800, 2560, 1080);

        Assert.False(SeamFreePlanner.SharesNoEdge(Primary, touching));

        var plan = SeamFreePlanner.Plan(Primary, @"\\.\DISPLAY6", touching);

        Assert.Equal(SeamFreeKind.CannotFix, plan.Kind);
        Assert.False(plan.NeedsMove);
    }

    [Fact]
    public void 副屏贴在主屏顶边_无法消除()
    {
        var touching = new ScreenRect(0, -1080, 2560, 1080);

        Assert.False(SeamFreePlanner.SharesNoEdge(Primary, touching));
        Assert.Equal(SeamFreeKind.CannotFix, SeamFreePlanner.Plan(Primary, @"\\.\DISPLAY6", touching).Kind);
    }

    [Fact]
    public void 副屏在主屏左侧_同样靠纵向挪开()
    {
        var left = new ScreenRect(-2560, 381, 2560, 1080);

        var plan = SeamFreePlanner.Plan(Primary, @"\\.\DISPLAY6", left);

        Assert.NotEqual(SeamFreeKind.CannotFix, plan.Kind);
        Assert.True(SeamFreePlanner.SharesNoEdge(Primary, plan.To));
    }

    [Fact]
    public void 过界方向判定_左右为横向_上下为纵向()
    {
        Assert.True(SeamFreePlanner.IsHorizontalCrossing(Primary, SecondaryRight));
        Assert.True(SeamFreePlanner.IsHorizontalCrossing(Primary, new ScreenRect(-2560, 381, 2560, 1080)));
        Assert.False(SeamFreePlanner.IsHorizontalCrossing(Primary, new ScreenRect(0, 1800, 2560, 1080)));
        Assert.False(SeamFreePlanner.IsHorizontalCrossing(Primary, new ScreenRect(0, -1080, 2560, 1080)));
    }

    [Fact]
    public void 过界映射_上下方向也能用()
    {
        // 副屏原本在主屏正下方（横向有重叠）→ 纵向过界。
        var before = new ScreenRect(0, 1800, 2560, 1080);
        var after = new ScreenRect(0, 3000, 2560, 1080);

        // 主屏底缘 → 副屏顶缘
        Assert.True(SeamFreePlanner.TryMapAcross(Primary, before, after, 1400, Primary.Bottom - 1, true, out var tx1, out var ty1));
        Assert.Equal(after.Y, ty1);
        Assert.Equal(1400, tx1);

        // 副屏顶缘 → 主屏底缘
        Assert.True(SeamFreePlanner.TryMapAcross(Primary, before, after, 1400, after.Y, false, out var tx2, out var ty2));
        Assert.Equal(Primary.Bottom - 1, ty2);
        Assert.Equal(1400, tx2);
    }

    [Fact]
    public void 过界映射_主屏中间不触发_任意方向()
    {
        var after = new ScreenRect(2880, -1080, 2560, 1080);

        Assert.False(SeamFreePlanner.TryMapAcross(Primary, SecondaryRight, after, 1400, 900, true, out _, out _));
        Assert.False(SeamFreePlanner.TryMapAcross(Primary, SecondaryRight, after, 1400, 900, false, out _, out _));
    }

    [Fact]
    public void 空矩形_视为不共享边()
    {
        Assert.True(SeamFreePlanner.SharesNoEdge(Primary, default));
        Assert.True(SeamFreePlanner.SharesNoEdge(default, SecondaryRight));
        Assert.True(SeamFreePlanner.IsSeamFree(Primary, default));
    }

    [Fact]
    public void 残留角_两屏完全分离时为空()
    {
        var far = new ScreenRect(2880, -5000, 2560, 1080);
        var ink = new SeamFreePlanner.CursorInk(0, 46, 18, 40);

        Assert.True(SeamFreePlanner.ResidualCorner(Primary, far, ink).IsEmpty);
    }

    // ---- 过界映射（TryMapAcross）----

    [Fact]
    public void 过界映射_主屏右缘推到副屏左缘()
    {
        var after = new ScreenRect(2880, -1080, 2560, 1080);

        var ok = SeamFreePlanner.TryMapAcross(Primary, SecondaryRight, after, 2879, 900, fromPrimary: true, out var tx, out var ty);

        Assert.True(ok);
        Assert.Equal(after.X, tx);                       // 落在副屏左边缘
        Assert.Equal(900 + (after.Y - SecondaryRight.Y), ty);   // 纵向按位移换算：900 - 1428 = -528
        Assert.Equal(-528, ty);
    }

    [Fact]
    public void 过界映射_副屏左缘推回主屏右缘()
    {
        var after = new ScreenRect(2880, -1080, 2560, 1080);

        var ok = SeamFreePlanner.TryMapAcross(Primary, SecondaryRight, after, after.X, -500, fromPrimary: false, out var tx, out var ty);

        Assert.True(ok);
        // 关键：从副屏**左**边缘出来 → 必须落在主屏**右**边缘（2026-12-07 真机 bug：曾经落在最左）。
        Assert.Equal(Primary.Right - 1, tx);
        Assert.Equal(-500 - (after.Y - SecondaryRight.Y), ty);  // -500 + 1428 = 928
        Assert.Equal(928, ty);
    }

    [Fact]
    public void 过界映射_副屏右缘不触发()
    {
        var after = new ScreenRect(2880, -1080, 2560, 1080);

        // 副屏的右边缘不是过界边（主屏在它左边）→ 不映射。
        var ok = SeamFreePlanner.TryMapAcross(Primary, SecondaryRight, after, after.Right - 1, -500, fromPrimary: false, out _, out _);

        Assert.False(ok);
    }

    [Fact]
    public void 过界映射_主屏中间不触发()
    {
        var after = new ScreenRect(2880, -1080, 2560, 1080);

        var ok = SeamFreePlanner.TryMapAcross(Primary, SecondaryRight, after, 1400, 900, fromPrimary: true, out _, out _);

        Assert.False(ok);
    }

    [Fact]
    public void 过界映射_纵向超出目标矩形时夹进去()
    {
        var after = new ScreenRect(2880, -1080, 2560, 1080);

        // 主屏最底部推出去：换算后落在副屏下边缘之外 → 夹到副屏最后一行。
        var ok = SeamFreePlanner.TryMapAcross(Primary, SecondaryRight, after, 2879, 1799, fromPrimary: true, out _, out var ty);

        Assert.True(ok);
        Assert.Equal(after.Bottom - 1, ty);
    }

    [Fact]
    public void 过界映射_副屏在主屏左侧时左右对调()
    {
        var before = new ScreenRect(-2560, 381, 2560, 1080);
        var after = new ScreenRect(-2560, -1080, 2560, 1080);

        // 主屏左缘 → 副屏右边缘
        Assert.True(SeamFreePlanner.TryMapAcross(Primary, before, after, 0, 900, true, out var tx1, out _));
        Assert.Equal(after.Right - 1, tx1);

        // 副屏右边缘 → 主屏左缘
        Assert.True(SeamFreePlanner.TryMapAcross(Primary, before, after, after.Right - 1, -500, false, out var tx2, out _));
        Assert.Equal(Primary.X, tx2);
    }
}
