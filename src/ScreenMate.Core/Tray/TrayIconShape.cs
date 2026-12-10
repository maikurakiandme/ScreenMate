namespace ScreenMate.Core.Tray;

/// <summary>托盘图标形状里的一个点（像素坐标，坐标空间 = <c>[0, size]</c>）。</summary>
/// <param name="X">横坐标。</param>
/// <param name="Y">纵坐标。</param>
public readonly record struct TrayIconPoint(double X, double Y);

/// <summary>托盘图标的一个部件：要么用当前颜色填充，要么擦成透明（负空间）。</summary>
public enum TrayIconPartKind
{
    /// <summary>用当前颜色填充（闭合轮廓）。</summary>
    Fill,

    /// <summary>擦成透明（闭合轮廓，或带线宽的开放折线）。</summary>
    Erase,
}

/// <summary>托盘图标的一个部件。</summary>
/// <param name="Kind">填充还是擦除。</param>
/// <param name="Points">轮廓点（按顺序连起来）。</param>
/// <param name="Closed">是否闭合。</param>
/// <param name="StrokeWidth">开放折线的线宽（像素）；闭合轮廓为 0。</param>
public sealed record TrayIconPart(
    TrayIconPartKind Kind,
    IReadOnlyList<TrayIconPoint> Points,
    bool Closed,
    double StrokeWidth = 0);

/// <summary>
/// 托盘图标的**形状**（纯几何，无 GDI 依赖）：与应用图标同一套轮廓 ——
/// 主屏在左下（带横条）、副屏在右上向外倾斜 10° 露出大半、里面一个线条笑脸。
///
/// <para><b>为什么形状放在 Core</b>：托盘图标是单色的，形状与配色完全解耦；
/// 形状是纯逻辑（几何 + 按尺寸分档），可以单测；App 层的渲染器只负责把它栅格化
/// （docs/design/40 §4.4）。</para>
///
/// <para><b>为什么按尺寸分档</b>：托盘图标只有 16 / 20 / 24 / 32 四档，
/// 细节量必须随尺寸降级 —— 16px 画不出眼睛和两条横条，硬画只会糊成一团
/// （应用图标的 16 / 24 / 32 专用简化版是同一条规则）。</para>
///
/// <para>部件顺序即绘制顺序：副屏填充 → 擦掉主屏周围的负空间与笑脸 → 主屏填充 → 擦掉横条。</para>
/// </summary>
public static class TrayIconShape
{
    // ---- 设计参数（256 画布；与应用图标 tools/make-icons.ps1 同一套） ----------------
    private const double FrontX = 10;
    private const double FrontY = 106;
    private const double FrontW = 160;
    private const double FrontH = 112;
    private const double FrontR = 22;

    private const double BackX = 76;
    private const double BackY = 20;
    private const double BackW = 176;
    private const double BackH = 128;
    private const double BackR = 22;

    /// <summary>副屏绕自身中心旋转的角度（负值 = 右侧上扬）。</summary>
    private const double BackRotation = -10;

    /// <summary>笑脸圆心（应用图标里「副屏露出区域最大内切圆」的解）。</summary>
    private const double FaceCx = 196;
    private const double FaceCy = 68;

    /// <summary>那个最大内切圆的半径（圆心到副屏上缘 / 右缘 / 主屏圆角的距离）。</summary>
    private const double FaceSolvedRadius = 53.71;

    /// <summary>主屏周围的负空间宽度（256 画布单位；16px 下约 1 像素）。</summary>
    private const double GapUnits = 16;

    /// <summary>整体留边（256 画布单位）。托盘图标要尽量占满。</summary>
    private const double FitMargin = 2;

    /// <summary>笑脸与边界的余量（256 画布单位）。</summary>
    private const double FaceMargin = 4;

    private const int ArcSegments = 12;
    private const int SmileSegments = 24;

    /// <summary>生成某个像素尺寸下的形状。</summary>
    /// <param name="size">帧边长（像素）。</param>
    /// <returns>按绘制顺序排列的部件；坐标在 <c>[0, size]</c> 内。</returns>
    public static IReadOnlyList<TrayIconPart> Build(int size)
    {
        if (size <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, "尺寸必须是正数");
        }

        var level = LevelFor(size);
        var backCenter = (BackX + (BackW / 2), BackY + (BackH / 2));
        var back = RoundRect(BackX, BackY, BackW, BackH, BackR).Select(p => Rotate(p, backCenter, BackRotation)).ToList();
        var front = RoundRect(FrontX, FrontY, FrontW, FrontH, FrontR);

        // 适配：尽量占满画布（内容包围盒 → 缩放 + 居中）
        var all = back.Concat(front).ToList();
        var x0 = all.Min(p => p.X);
        var x1 = all.Max(p => p.X);
        var y0 = all.Min(p => p.Y);
        var y1 = all.Max(p => p.Y);
        var fit = Math.Min((256 - (FitMargin * 2)) / (x1 - x0), (256 - (FitMargin * 2)) / (y1 - y0));
        var tx = ((256 - ((x1 - x0) * fit)) / 2) - (x0 * fit);
        var ty = ((256 - ((y1 - y0) * fit)) / 2) - (y0 * fit);
        var unit = size / 256.0;
        (double X, double Y) Place((double X, double Y) p) => ((p.X * fit) + tx, (p.Y * fit) + ty);
        (double X, double Y) PlaceBack((double X, double Y) p) => Place(Rotate(p, backCenter, BackRotation));
        TrayIconPoint Pixel((double X, double Y) p) => new(p.X * unit, p.Y * unit);

        var parts = new List<TrayIconPart>();

        // 1. 副屏
        parts.Add(new TrayIconPart(TrayIconPartKind.Fill, back.Select(p => Pixel(Place(p))).ToList(), true));

        // 2. 主屏周围的负空间（把副屏被主屏盖住的那一圈擦掉，两块屏才分得开）
        var gap = RoundRect(
            FrontX - GapUnits,
            FrontY - GapUnits,
            FrontW + (GapUnits * 2),
            FrontH + (GapUnits * 2),
            FrontR + GapUnits);
        parts.Add(new TrayIconPart(TrayIconPartKind.Erase, gap.Select(p => Pixel(Place(p))).ToList(), true));

        // 3. 笑脸（擦成透明）
        var faceRadius = FaceSolvedRadius - GapUnits - FaceMargin;
        var eyeWidth = level.StrokeWidth;
        var eyeHeight = level.EyeDot ? level.StrokeWidth : level.StrokeWidth * 1.7;
        var eyeDx = faceRadius * 0.38;
        var eyeCy = FaceCy - (faceRadius * 0.24);
        if (!level.SmileOnly)
        {
            foreach (var sign in new[] { -1, 1 })
            {
                var cx = FaceCx + (sign * eyeDx);
                var eye = RoundRect(cx - (eyeWidth / 2), eyeCy - (eyeHeight / 2), eyeWidth, eyeHeight, eyeWidth / 2, 6);
                parts.Add(new TrayIconPart(TrayIconPartKind.Erase, eye.Select(p => Pixel(PlaceBack(p))).ToList(), true));
            }
        }

        var smile = Quad(
            (FaceCx - (faceRadius * 0.5), FaceCy + (faceRadius * 0.14)),
            (FaceCx, FaceCy + (faceRadius * 0.78)),
            (FaceCx + (faceRadius * 0.5), FaceCy + (faceRadius * 0.14)));
        parts.Add(new TrayIconPart(
            TrayIconPartKind.Erase,
            smile.Select(p => Pixel(PlaceBack(p))).ToList(),
            false,
            level.StrokeWidth * fit * unit));

        // 4. 主屏
        parts.Add(new TrayIconPart(TrayIconPartKind.Fill, front.Select(p => Pixel(Place(p))).ToList(), true));

        // 5. 主屏上的横条（擦成透明；整体垂直居中）
        var barsX = FrontX + 22;
        var barsHeight = level.Bars.Sum(b => b.Height) + (level.BarGap * (level.Bars.Count - 1));
        var barY = FrontY + ((FrontH - barsHeight) / 2);
        foreach (var bar in level.Bars)
        {
            var rect = RoundRect(barsX, barY, bar.Width, bar.Height, bar.Height / 2, 6);
            parts.Add(new TrayIconPart(TrayIconPartKind.Erase, rect.Select(p => Pixel(Place(p))).ToList(), true));
            barY += bar.Height + level.BarGap;
        }

        return parts;
    }

    private sealed record Bar(double Width, double Height);

    private sealed record Level(IReadOnlyList<Bar> Bars, double BarGap, double StrokeWidth, bool SmileOnly, bool EyeDot);

    /// <summary>按尺寸分档：越小细节越少。</summary>
    /// <para>描边宽度写的是 256 画布单位，但换算到实际像素后都在 1.2~1.4px ——
    /// 单色图标的擦除描边再细就分不开了（0.9px 的抗锯齿弧线会糊成灰影）。</para>
    private static Level LevelFor(int size)
    {
        if (size <= 16)
        {
            // 16px：一条横条 + 只留笑弧（眼睛在这个尺寸下就是两个噪点）
            return new Level([new Bar(104, 26)], 0, 20, SmileOnly: true, EyeDot: false);
        }

        if (size <= 20)
        {
            return new Level([new Bar(80, 21), new Bar(112, 21)], 14, 16, SmileOnly: false, EyeDot: true);
        }

        if (size <= 24)
        {
            return new Level([new Bar(80, 21), new Bar(112, 21)], 14, 14, SmileOnly: false, EyeDot: true);
        }

        return new Level([new Bar(84, 18), new Bar(116, 18)], 13, 11, SmileOnly: false, EyeDot: false);
    }

    private static List<(double X, double Y)> RoundRect(double x, double y, double w, double h, double r, int segments = ArcSegments)
    {
        var points = new List<(double X, double Y)>();
        (double Cx, double Cy, double Start)[] arcs =
        [
            (x + w - r, y + r, -90),
            (x + w - r, y + h - r, 0),
            (x + r, y + h - r, 90),
            (x + r, y + r, 180),
        ];

        foreach (var (cx, cy, start) in arcs)
        {
            for (var i = 0; i <= segments; i++)
            {
                var radians = (start + (90.0 * i / segments)) * Math.PI / 180.0;
                points.Add((cx + (r * Math.Cos(radians)), cy + (r * Math.Sin(radians))));
            }
        }

        return points;
    }

    private static List<(double X, double Y)> Quad((double X, double Y) p0, (double X, double Y) p1, (double X, double Y) p2)
    {
        var points = new List<(double X, double Y)>(SmileSegments + 1);
        for (var i = 0; i <= SmileSegments; i++)
        {
            var t = i / (double)SmileSegments;
            var u = 1 - t;
            points.Add((
                (u * u * p0.X) + (2 * u * t * p1.X) + (t * t * p2.X),
                (u * u * p0.Y) + (2 * u * t * p1.Y) + (t * t * p2.Y)));
        }

        return points;
    }

    private static (double X, double Y) Rotate((double X, double Y) p, (double X, double Y) center, double degrees)
    {
        var radians = degrees * Math.PI / 180.0;
        var dx = p.X - center.X;
        var dy = p.Y - center.Y;
        return (
            center.X + (dx * Math.Cos(radians)) - (dy * Math.Sin(radians)),
            center.Y + (dx * Math.Sin(radians)) + (dy * Math.Cos(radians)));
    }
}
