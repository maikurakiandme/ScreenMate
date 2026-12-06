using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Tests;

/// <summary>
/// 智能模式（接缝裁剪光标）的引擎行为（docs/design/21-seam-clipped-cursor.md）。
///
/// 核心命题：
/// - 换图成功 → 位置内缩随裁剪深度放松（热点能贴到屏幕边缘，差 2~3 物理像素）；
/// - 热点进接缝带 → 换图；离开（含迟滞）→ 还原系统光标；
/// - 替换失败（读不到位图 / 校验不过 / 看门狗拉不起来）→ **退回保守模式**
///   （宁可边缘差一点够不到，也不能让副屏边缘出现碎片）。
/// </summary>
public class SeamCursorEngineTests
{
    private static readonly ScreenRect Primary = new(0, 0, 2880, 1800);
    private static readonly ScreenRect Secondary = new(2880, 381, 2560, 1080);
    private static readonly MonitorBounds SecondaryMonitor = new(Secondary, 96);

    /// <summary>箭头：墨迹向右 12px@96 → 含端点换算 + 余量 = 26 物理像素 @200%。</summary>
    private static readonly CursorMetrics Arrow = new(32, 32, 0, 0, 96, InkRight: 12, InkDown: 19);

    /// <summary>保守/未裁剪时的右侧内缩（墨迹 26）。</summary>
    private const int FullInkInset = 26;

    private sealed class FakeClipper : ICursorClipper
    {
        public ScreenRect? Current { get; private set; }

        public int CursorX { get; set; } = 1000;

        public int CursorY { get; set; } = 900;

        public bool ClipTo(ScreenRect rect)
        {
            Current = rect;
            return true;
        }

        public void Release() => Current = null;

        public ScreenRect? GetCurrentClip() => Current;

        public bool TryGetCursorPosition(out int x, out int y)
        {
            x = CursorX;
            y = CursorY;
            return true;
        }

        public bool MoveCursorTo(int x, int y)
        {
            CursorX = x;
            CursorY = y;
            return true;
        }
    }

    private sealed class FakeSurface : ITakeoverSurface
    {
        public Task ShowAsync(ScreenRect target, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task HideAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeMetrics : ICursorMetricsProvider
    {
        public CursorMetrics GetMetrics() => Arrow;
    }

    /// <summary>模拟钩子看到的未钳制位置（用户的手的真实意图）。</summary>
    private sealed class FakeRawPosition : IRawCursorPosition
    {
        public int X { get; set; } = 1000;

        public int Y { get; set; } = 900;

        public bool IsInputActive { get; set; } = true;

        public bool TryGetRawPosition(out int x, out int y)
        {
            x = X;
            y = Y;
            return true;
        }
    }

    private sealed class FakeSeamClipper : ISeamClipper
    {
        public bool IsSupported { get; set; } = true;

        public bool IsClipping { get; private set; }

        public CursorClipDepth SafeDepth { get; set; } = CursorClipDepth.None;

        public int PrepareCalls { get; private set; }

        public int RestoreCalls { get; private set; }

        public List<CursorClipDepth> Applied { get; } = new();

        /// <summary>替换是否失败（模拟读不到位图 / 读回校验不过）。</summary>
        public bool ApplyFails { get; set; }

        public void Prepare(int primaryDpi) => PrepareCalls++;

        public SeamClipResult TryApply(CursorClipDepth depth)
        {
            if (ApplyFails)
            {
                return SeamClipResult.Failed;
            }

            if (depth.IsNone)
            {
                if (IsClipping)
                {
                    Restore();
                    return SeamClipResult.Applied;
                }

                return SeamClipResult.Unchanged;
            }

            Applied.Add(depth);
            IsClipping = true;
            SafeDepth = depth;
            return SeamClipResult.Applied;
        }

        public void Restore()
        {
            RestoreCalls++;
            IsClipping = false;
            SafeDepth = CursorClipDepth.None;
        }
    }

    private sealed class FakeVisibility : ICursorVisibilityProvider
    {
        public bool IsCursorVisible { get; set; } = true;
    }

    private static CompatDisplayEngine Create(
        FakeClipper clipper,
        FakeSeamClipper seam,
        List<string>? logs = null,
        FakeRawPosition? raw = null,
        ICursorVisibilityProvider? visibility = null)
        => new(
            clipper,
            new FakeSurface(),
            message => logs?.Add(message),
            onTampered: null,
            cursorMetrics: new FakeMetrics(),
            conservativeBoundary: false,
            seamClipper: seam,
            smartBoundary: true,
            rawPosition: raw,
            cursorVisibility: visibility);

    private static CompatDisplayEngine CreateConservative(FakeClipper clipper)
        => new(
            clipper,
            new FakeSurface(),
            null,
            onTampered: null,
            cursorMetrics: new FakeMetrics(),
            conservativeBoundary: true,
            seamClipper: null,
            smartBoundary: false);

    private static Task EnterAsync(CompatDisplayEngine engine)
        => engine.EnterTakeoverAsync(new TakeoverContext(
            Primary,
            Secondary,
            new[] { new MonitorBounds(Primary, 192), SecondaryMonitor },
            192));

    [Fact]
    public async Task 进接缝带换图后内缩随裁剪深度放松()
    {
        var clipper = new FakeClipper();
        var seam = new FakeSeamClipper();
        var raw = new FakeRawPosition { X = Primary.Right, Y = 900 };
        var engine = Create(clipper, seam, raw: raw);

        await EnterAsync(engine);

        // 未裁剪时按全墨迹内缩（图像绝不越界）。
        Assert.Equal(Primary.Right - FullInkInset, clipper.Current!.Value.Right);

        // 用户的手顶到接缝（原始坐标 d=0）→ 深度直接对准意图。
        clipper.CursorX = Primary.Right - FullInkInset;
        engine.ContainCursor();
        Assert.True(seam.IsClipping);
        Assert.NotEmpty(seam.Applied);

        // 下一轮：裁剪已生效（SafeDepth=0）→ 内缩放松到安全余量。
        engine.ContainCursor();

        Assert.True(
            clipper.Current!.Value.Right >= Primary.Right - 3,
            $"裁剪后内缩应放松到边缘，实际 right={clipper.Current!.Value.Right}");
    }

    [Fact]
    public async Task 离开接缝带_含迟滞_时还原系统光标()
    {
        var clipper = new FakeClipper();
        var seam = new FakeSeamClipper();
        var engine = Create(clipper, seam);

        await EnterAsync(engine);

        clipper.CursorX = Primary.Right - FullInkInset;
        engine.ContainCursor();
        Assert.True(seam.IsClipping);

        // 走远到迟滞之外 → 还原。
        clipper.CursorX = Primary.Right - 200;
        engine.ContainCursor();

        Assert.False(seam.IsClipping);
        Assert.True(seam.RestoreCalls >= 1);
    }

    [Fact]
    public async Task 应用隐藏光标时_接缝处不留死区()
    {
        var clipper = new FakeClipper();
        var seam = new FakeSeamClipper();
        var visibility = new FakeVisibility { IsCursorVisible = false };
        var engine = Create(clipper, seam, visibility: visibility);

        await EnterAsync(engine);

        // 屏幕上没有光标 → 没有任何墨迹会越过接缝 → 裁剪矩形 = 主屏完整矩形（无死区）。
        Assert.Equal(Primary.Right, clipper.Current!.Value.Right);

        // 光标就在接缝边上也一样不内缩。
        clipper.CursorX = Primary.Right - 1;
        engine.ContainCursor();

        Assert.Equal(Primary.Right, clipper.Current!.Value.Right);
    }

    [Fact]
    public async Task 应用隐藏光标时_不换图且保持裁剪变体()
    {
        var clipper = new FakeClipper();
        var seam = new FakeSeamClipper();
        var visibility = new FakeVisibility { IsCursorVisible = false };
        var engine = Create(clipper, seam, visibility: visibility);

        await EnterAsync(engine);

        clipper.CursorX = Primary.Right - 1;
        engine.ContainCursor();

        // 隐藏态下读到的光标句柄不可信 → 不换图；也不会还原已装的变体。
        Assert.Empty(seam.Applied);
        Assert.Equal(0, seam.RestoreCalls);
    }

    [Fact]
    public async Task 光标可见时_接缝处仍按墨迹内缩()
    {
        var clipper = new FakeClipper();
        var seam = new FakeSeamClipper();
        var visibility = new FakeVisibility { IsCursorVisible = true };
        var engine = Create(clipper, seam, visibility: visibility);

        await EnterAsync(engine);

        // 回归：光标可见时仍然内缩（碎片防护不能丢）。
        Assert.Equal(Primary.Right - FullInkInset, clipper.Current!.Value.Right);
    }

    [Fact]
    public async Task 换图失败时退回保守模式()
    {
        var clipper = new FakeClipper();
        var seam = new FakeSeamClipper { ApplyFails = true };
        var logs = new List<string>();
        var engine = Create(clipper, seam, logs);

        await EnterAsync(engine);

        clipper.CursorX = Primary.Right - FullInkInset;
        engine.ContainCursor();

        // 退回保守模式：裁剪矩形按全墨迹内缩（副屏边缘不会出现碎片）。
        Assert.Equal(Primary.Right - FullInkInset, clipper.Current!.Value.Right);
        Assert.Contains(logs, message => message.Contains("退回保守模式"));
    }

    [Fact]
    public async Task 裁剪执行器不可用时一开始就按保守模式裁剪()
    {
        var clipper = new FakeClipper();
        var seam = new FakeSeamClipper { IsSupported = false };
        var engine = Create(clipper, seam);

        await EnterAsync(engine);

        Assert.Equal(Primary.Right - FullInkInset, clipper.Current!.Value.Right);
    }

    [Fact]
    public async Task 退出接管时还原系统光标()
    {
        var clipper = new FakeClipper();
        var seam = new FakeSeamClipper();
        var engine = Create(clipper, seam);

        await EnterAsync(engine);

        clipper.CursorX = Primary.Right - FullInkInset;
        engine.ContainCursor();
        Assert.True(seam.IsClipping);

        await engine.ExitTakeoverAsync();

        Assert.False(seam.IsClipping);
        Assert.True(seam.RestoreCalls >= 1);
    }

    [Fact]
    public async Task 位置兜底保证画出来的墨迹不越界()
    {
        var clipper = new FakeClipper();
        var seam = new FakeSeamClipper();
        var raw = new FakeRawPosition { X = Primary.Right, Y = 900 };
        var engine = Create(clipper, seam, raw: raw);

        await EnterAsync(engine);

        // 反复逼近接缝：每一轮都断言不变式——裁剪矩形右缘对应的位置，
        // 热点 + 正在绘制的墨迹（SafeDepth + 余量）不会越过接缝。
        for (var i = 0; i < 12; i++)
        {
            clipper.CursorX = Math.Min(clipper.CursorX + 8, Primary.Right - 1);
            engine.ContainCursor();

            var rect = clipper.Current!.Value;
            var maxHotspot = rect.Right - 1;
            var drawn = seam.SafeDepth.IsNone ? FullInkInset : seam.SafeDepth.Right + SeamClipPlanner.SafetyMargin;

            Assert.True(
                maxHotspot + drawn <= Primary.Right - 1,
                $"不变式被破坏：热点 {maxHotspot} + 画出墨迹 {drawn} 越过接缝 {Primary.Right}");
        }
    }

    [Fact]
    public async Task 角落段没有相邻屏时裁剪矩形放开到主屏完整矩形()
    {
        var clipper = new FakeClipper { CursorX = 2853, CursorY = 100 };
        var seam = new FakeSeamClipper();
        var engine = Create(clipper, seam);

        await EnterAsync(engine);

        // 副屏竖直居中（y∈[381,1461]）→ 主屏右缘上段 y=100 没有相邻屏：
        // 不内缩，热点能顶到屏幕最边缘（2026-11-29 真机验证反馈）。
        Assert.Equal(Primary, clipper.Current);

        // 下移到相邻段 → 切回内缩矩形（图像绝不越界）。
        clipper.CursorY = 900;
        engine.ContainCursor();

        Assert.Equal(Primary.Right - FullInkInset, clipper.Current!.Value.Right);
    }

    [Fact]
    public async Task 保守模式的角落段也放开到主屏完整矩形()
    {
        var clipper = new FakeClipper { CursorX = 2853, CursorY = 100 };
        var engine = CreateConservative(clipper);

        await EnterAsync(engine);

        Assert.Equal(Primary, clipper.Current);

        clipper.CursorY = 900;
        engine.ContainCursor();

        Assert.Equal(Primary.Right - FullInkInset, clipper.Current!.Value.Right);
    }
}
