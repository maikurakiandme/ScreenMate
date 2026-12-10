using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using ScreenMate.App.Themes;
using ScreenMate.App.Tray;
using ScreenMate.Core.Themes;

namespace ScreenMate.App.Diagnostics;

/// <summary>
/// 托盘图标渲染预览（诊断工具，<c>--tray-icon-preview [目录]</c>）。
///
/// <para><b>为什么需要它</b>：托盘图标是运行时渲染的（<see cref="TrayIconRenderer" />，
/// 按主题 / 强调色出图），真机上要肉眼确认只能去任务栏悬停 —— 而「图标在溢出区」时
/// 合成输入打不开弹层（docs/design/29）。这里把两态各尺寸直接导成 PNG + 一张对照图，
/// 不需要任务栏就能目检形状与配色（docs/design/40 §4.4）。</para>
///
/// <para>在单实例互斥体之前分流，不影响正在运行的实例。</para>
/// </summary>
internal static class TrayIconPreview
{
    /// <summary>预览用的尺寸（与渲染器默认帧一致）。</summary>
    private static readonly int[] Sizes = [16, 20, 24, 32];

    /// <summary>跑一遍预览：导出 PNG。</summary>
    /// <param name="args">命令行（<c>--tray-icon-preview [目录]</c>）。</param>
    /// <param name="log">日志回调（可空）。</param>
    public static void Run(string[] args, Action<string>? log = null)
    {
        var directory = ResolveDirectory(args);
        Directory.CreateDirectory(directory);

        var variant = ThemeModes.Resolve(ThemeMode.Auto, ThemeSystemProbe.IsSystemLight());
        var highContrast = ThemeSystemProbe.IsHighContrast();

        var surface = ThemeTokens.ColorOf("SurfaceBase", variant)!.Value;
        var fallback = ThemeTokens.ColorOf("AccentBase", variant)!.Value;
        var baseAccent = highContrast ? fallback : ThemeSystemProbe.ReadAccentColor() ?? fallback;
        var accent = ThemeAccent.Derive(baseAccent, surface);

        var idle = highContrast
            ? ToThemeColor(HighContrastResources.CurrentColor(HighContrastRole.WindowText))
            : ThemeTokens.ColorOf("TextSecondary", variant)!.Value;
        var active = highContrast
            ? ToThemeColor(HighContrastResources.CurrentColor(HighContrastRole.Highlight))
            : accent.Foreground;

        Write(log, $"[tray-preview] 变体={variant}，高对比度={highContrast}，"
            + $"空闲色={idle.ToHexRgb()}，接管色={active.ToHexRgb()}");
        Write(log, $"[tray-preview] 输出目录：{directory}");

        var idleBitmaps = RenderAll(idle);
        var activeBitmaps = RenderAll(active);

        for (var i = 0; i < Sizes.Length; i++)
        {
            Save(idleBitmaps[i], Path.Combine(directory, $"idle-{Sizes[i]}.png"));
            Save(activeBitmaps[i], Path.Combine(directory, $"active-{Sizes[i]}.png"));
        }

        // 对照图：浅色 / 深色底上各放一份（托盘图标必须两种任务栏上都看得清）。
        using (var light = BuildSheet(idleBitmaps, activeBitmaps, Color.FromArgb(255, 255, 255, 255)))
        {
            Save(light, Path.Combine(directory, "sheet-light.png"));
        }

        using (var dark = BuildSheet(idleBitmaps, activeBitmaps, Color.FromArgb(255, 31, 31, 31)))
        {
            Save(dark, Path.Combine(directory, "sheet-dark.png"));
        }

        foreach (var bitmap in idleBitmaps.Concat(activeBitmaps))
        {
            bitmap?.Dispose();
        }

        Write(log, "[tray-preview] 完成。");
    }

    /// <summary>每个尺寸各渲染一张位图（渲染失败的那一格返回 null）。</summary>
    /// <param name="color">字形颜色。</param>
    /// <returns>与 <see cref="Sizes" /> 等长的位图数组。</returns>
    private static Bitmap?[] RenderAll(ThemeColor color)
    {
        var result = new Bitmap?[Sizes.Length];

        for (var i = 0; i < Sizes.Length; i++)
        {
            var size = Sizes[i];
            using var icon = TrayIconRenderer.Render(color, TrayIconRenderer.MonitorGlyph, [size]);
            result[i] = icon?.ToBitmap();
        }

        return result;
    }

    /// <summary>对照图：两行（空闲 / 接管）× 各尺寸，放大 4 倍（最近邻，看得清边缘）。</summary>
    /// <param name="idle">空闲态位图。</param>
    /// <param name="active">接管态位图。</param>
    /// <param name="background">底色。</param>
    /// <returns>对照图位图（调用方负责释放）。</returns>
    private static Bitmap BuildSheet(IReadOnlyList<Bitmap?> idle, IReadOnlyList<Bitmap?> active, Color background)
    {
        const int cell = 144;   // 每格边长
        const int label = 24;   // 顶部标签高度
        var width = cell * Sizes.Length;
        var height = (cell + label) * 2;

        var sheet = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(sheet);
        g.Clear(background);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using var font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point);
        using var text = new SolidBrush(background.GetBrightness() > 0.5 ? Color.Black : Color.White);

        DrawRow(g, idle, 0, cell, label, font, text, "idle");
        DrawRow(g, active, cell + label, cell, label, font, text, "active");

        return sheet;
    }

    private static void DrawRow(
        Graphics g,
        IReadOnlyList<Bitmap?> bitmaps,
        int top,
        int cell,
        int label,
        Font font,
        Brush text,
        string name)
    {
        for (var i = 0; i < bitmaps.Count; i++)
        {
            var x = i * cell;
            g.DrawString($"{name} {Sizes[i]}", font, text, x + 8, top + 4);

            var bitmap = bitmaps[i];
            if (bitmap is null)
            {
                g.DrawString("渲染失败", font, text, x + 8, top + label + 8);
                continue;
            }

            // 4 倍放大（最近邻）：16px 的图标直接看几乎看不出边缘问题。
            var scale = Math.Max(1, (cell - 16) / bitmap.Width);
            var drawn = bitmap.Width * scale;
            g.DrawImage(bitmap, x + ((cell - drawn) / 2), top + label + ((cell - drawn) / 2), drawn, drawn);
        }
    }

    private static void Save(Bitmap? bitmap, string path)
    {
        if (bitmap is null)
        {
            return;
        }

        bitmap.Save(path, ImageFormat.Png);
    }

    private static ThemeColor ToThemeColor(System.Windows.Media.Color color)
        => new(color.R, color.G, color.B, color.A);

    /// <summary>输出目录：命令行给了就用，没给落到 <c>%LOCALAPPDATA%\ScreenMate\tray-icon-preview</c>。</summary>
    /// <param name="args">命令行。</param>
    /// <returns>目录路径。</returns>
    private static string ResolveDirectory(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].Equals("--tray-icon-preview", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var next = i + 1 < args.Length ? args[i + 1] : null;
            if (!string.IsNullOrWhiteSpace(next) && !next.StartsWith("--", StringComparison.Ordinal))
            {
                return Path.GetFullPath(next);
            }
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ScreenMate",
            "tray-icon-preview");
    }

    private static void Write(Action<string>? log, string message)
    {
        Console.WriteLine(message);
        log?.Invoke(message);
    }
}
