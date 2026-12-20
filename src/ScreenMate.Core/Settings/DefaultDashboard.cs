using ScreenMate.Core.Display;

namespace ScreenMate.Core.Settings;

/// <summary>
/// 默认仪表盘：默认布局（按目标副屏 CSS 视口生成的自由布局）、默认外观与内置插件启用 / 顺序。
///
/// <para>这是「默认搭配」的唯一来源（docs/design/47-default-dashboard.md）：
/// App 层只在全新安装（settings.json 不存在）与设置页「恢复默认仪表盘」时调用它，
/// 几何计算 / 边界校验 / 归一化全部在这里（纯逻辑，有单测）。</para>
/// </summary>
public static class DefaultDashboard
{
    /// <summary>默认插件顺序（= 设置列表顺序；也是竖屏回退网格时的卡片顺序）。</summary>
    public static readonly IReadOnlyList<string> BuiltInPluginIds = new[]
    {
        "clock",
        "calendar",
        "weather",
        "sysmon",
        "token-usage",
    };

    /// <summary>无副屏 / 尺寸未知时的回退 CSS 视口。</summary>
    public const double FallbackCssWidth = 1920;

    /// <summary>无副屏 / 尺寸未知时的回退 CSS 视口。</summary>
    public const double FallbackCssHeight = 1080;

    /// <summary>竖屏判定：宽小于高的这个比例时不做自由布局，回退固定网格。</summary>
    public const double PortraitAspectThreshold = 1.15;

    /// <summary>标准布局（L7 结构）的最低 CSS 高度；低于它走紧凑三列（C 结构）。</summary>
    public const int StandardMinHeight = 1040;

    /// <summary>低于这个视口尺寸不做默认自由布局（回退固定网格）。</summary>
    public const int MinLayoutWidth = 1024;

    /// <summary>低于这个视口尺寸不做默认自由布局（回退固定网格）。</summary>
    public const int MinLayoutHeight = 600;

    private const int MinClockW = 120;
    private const int MinClockH = 80;
    private const int MinCalendarW = 160;
    private const int MinCalendarH = 160;
    private const int MinWeatherW = 120;
    private const int MinWeatherH = 80;
    private const int MinSysmonW = 180;
    private const int MinSysmonH = 160;
    private const int MinTokenW = 160;
    private const int MinTokenH = 120;

    /// <summary>
    /// 把副屏的物理像素矩形与 DPI 换成 WebView2 的 CSS 视口（物理 ÷ 缩放）。
    /// 没有副屏 / 尺寸无效时回退 1920×1080。
    /// </summary>
    public static (double Width, double Height) CssViewport(DisplayInfo? screen)
    {
        if (screen is null || screen.Rect.IsEmpty)
        {
            return (FallbackCssWidth, FallbackCssHeight);
        }

        var dpi = screen.Dpi > 0 ? screen.Dpi : 96;
        var scale = dpi / 96.0;
        var width = screen.Rect.Width / scale;
        var height = screen.Rect.Height / scale;
        if (width <= 0 || height <= 0)
        {
            return (FallbackCssWidth, FallbackCssHeight);
        }

        return (width, height);
    }

    /// <summary>
    /// 应用整套默认仪表盘（布局 + 外观 + 内置插件顺序 / 启用）。
    /// 不动壁纸，也不动第三方插件的启用状态（docs/design/47）。
    /// </summary>
    public static void Apply(AppSettings settings, double cssWidth, double cssHeight)
    {
        ArgumentNullException.ThrowIfNull(settings);

        ApplyAppearance(settings);

        settings.PluginOrder = BuiltInPluginIds.ToList();
        var builtIn = new HashSet<string>(BuiltInPluginIds, StringComparer.OrdinalIgnoreCase);
        settings.DisabledPlugins = settings.DisabledPlugins
            .Where(id => !builtIn.Contains(id))
            .ToList();

        var layout = BuildLayout(cssWidth, cssHeight);
        if (layout is null)
        {
            settings.LayoutMode = LayoutModes.Grid;
            settings.Layout = new List<LayoutItem>();
        }
        else
        {
            settings.LayoutMode = LayoutModes.Free;
            settings.Layout = layout;
        }
    }

    /// <summary>
    /// 全新安装（settings.json 不存在）的默认值：在 <see cref="Apply" /> 基础上启用必应每日一图壁纸。
    /// 「恢复默认仪表盘」不调用它（壁纸必须保留用户选择）。
    /// </summary>
    public static void ApplyFresh(AppSettings settings, double cssWidth, double cssHeight)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Apply(settings, cssWidth, cssHeight);
        settings.WallpaperNetworkSource = WallpaperNetworkSource.BingDaily;
    }

    /// <summary>全新安装：按副屏物理矩形 / DPI 换算 CSS 视口后应用默认值（无副屏时回退 1920×1080）。</summary>
    public static void ApplyFresh(AppSettings settings, DisplayInfo? screen)
    {
        var css = CssViewport(screen);
        ApplyFresh(settings, css.Width, css.Height);
    }

    private static void ApplyAppearance(AppSettings settings)
    {
        var defaults = CardAppearance.Defaults;
        settings.DashboardCardOpacity = defaults.OpacityPercent;
        settings.DashboardCardBlur = defaults.BlurPx;
        settings.DashboardCardBorder = defaults.Border;
        settings.DashboardCardSmartColor = defaults.SmartColor;
        settings.DashboardBlur = defaults.BlurPx > 0;
    }

    /// <summary>
    /// 按 CSS 视口生成默认自由布局（归一化 0..1）。
    /// 竖屏 / 尺寸过小 / 校验失败返回 <c>null</c>（调用方回退固定网格）。
    /// </summary>
    public static List<LayoutItem>? BuildLayout(double cssWidth, double cssHeight)
    {
        if (cssWidth < MinLayoutWidth || cssHeight < MinLayoutHeight)
        {
            return null;
        }

        // 竖屏：宽高比接近或窄于竖向 → 交给网格自动列数。
        if (cssWidth < cssHeight * PortraitAspectThreshold)
        {
            return null;
        }

        var pixels = cssHeight >= StandardMinHeight
            ? BuildStandard(cssWidth, cssHeight)
            : BuildCompact(cssWidth, cssHeight);

        if (!Validate(pixels, cssWidth, cssHeight))
        {
            return null;
        }

        return pixels.Select(p => new LayoutItem
        {
            PluginId = p.Id,
            X = p.X / cssWidth,
            Y = p.Y / cssHeight,
            W = p.W / cssWidth,
            H = p.H / cssHeight,
        }).ToList();
    }

    private readonly record struct PixelRect(string Id, int X, int Y, int W, int H);

    /// <summary>标准（横向、CSS 高 ≥ 1040）：左列 clock / token，中列 calendar，右列全高 weather，底行 sysmon。</summary>
    private static PixelRect[] BuildStandard(double cssWidth, double cssHeight)
    {
        const int margin = 24;
        const int gap = 16;

        var w = (int)Math.Round(cssWidth);
        var h = (int)Math.Round(cssHeight);
        var innerW = w - margin * 2;
        var innerH = h - margin * 2;

        var weatherW = Math.Clamp((int)Math.Round(innerW * 0.334, MidpointRounding.AwayFromZero), 500, 900);
        var leftW = innerW - weatherW - gap;
        var colA = (int)Math.Round(leftW * 0.468, MidpointRounding.AwayFromZero);
        var colB = leftW - colA - gap;

        var sysmonH = Math.Clamp((int)Math.Round(h * 0.40, MidpointRounding.AwayFromZero), 360, 520);
        var upperH = innerH - sysmonH - gap;
        var clockH = Math.Clamp((int)Math.Round(upperH * 0.342, MidpointRounding.AwayFromZero), 200, 320);
        var tokenH = upperH - clockH - gap;

        return new[]
        {
            new PixelRect("clock", margin, margin, colA, clockH),
            new PixelRect("token-usage", margin, margin + clockH + gap, colA, tokenH),
            new PixelRect("calendar", margin + colA + gap, margin, colB, upperH),
            new PixelRect("weather", w - margin - weatherW, margin, weatherW, innerH),
            new PixelRect("sysmon", margin, margin + upperH + gap, leftW, sysmonH),
        };
    }

    /// <summary>紧凑（横向、CSS 高 &lt; 1040）：左列 clock / calendar，中列全高 weather，右列 token / sysmon。</summary>
    private static PixelRect[] BuildCompact(double cssWidth, double cssHeight)
    {
        var w = (int)Math.Round(cssWidth);
        var h = (int)Math.Round(cssHeight);
        var margin = h >= 800 ? 24 : 16;
        var gap = h >= 800 ? 16 : 12;
        var innerW = w - margin * 2;
        var innerH = h - margin * 2;

        var colW = (innerW - gap * 2) / 3;
        var lastW = innerW - gap * 2 - colW * 2;

        const int clockH = 200;
        // 372：双厂商窗口的 Token 卡实测不出滚动条的最小高度（340 仍会出，2026-12-19 探针截图）。
        var tokenH = h >= 800 ? 372 : 320;
        var calendarH = innerH - clockH - gap;
        var sysmonH = innerH - tokenH - gap;

        var xLeft = margin;
        var xMid = xLeft + colW + gap;
        var xRight = xMid + colW + gap;

        return new[]
        {
            new PixelRect("clock", xLeft, margin, colW, clockH),
            new PixelRect("calendar", xLeft, margin + clockH + gap, colW, calendarH),
            new PixelRect("weather", xMid, margin, colW, innerH),
            new PixelRect("token-usage", xRight, margin, lastW, tokenH),
            new PixelRect("sysmon", xRight, margin + tokenH + gap, lastW, sysmonH),
        };
    }

    /// <summary>校验：整数像素、在视口内、互不重叠、每张卡不低于插件 manifest 的 minSize。</summary>
    private static bool Validate(PixelRect[] rects, double cssWidth, double cssHeight)
    {
        var w = (int)Math.Round(cssWidth);
        var h = (int)Math.Round(cssHeight);

        foreach (var r in rects)
        {
            if (r.W <= 0 || r.H <= 0 || r.X < 0 || r.Y < 0 || r.X + r.W > w || r.Y + r.H > h)
            {
                return false;
            }

            var (minW, minH) = MinSize(r.Id);
            if (r.W < minW || r.H < minH)
            {
                return false;
            }
        }

        for (var i = 0; i < rects.Length; i++)
        {
            for (var j = i + 1; j < rects.Length; j++)
            {
                var a = rects[i];
                var b = rects[j];
                if (a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static (int MinW, int MinH) MinSize(string id) => id switch
    {
        "clock" => (MinClockW, MinClockH),
        "calendar" => (MinCalendarW, MinCalendarH),
        "weather" => (MinWeatherW, MinWeatherH),
        "sysmon" => (MinSysmonW, MinSysmonH),
        "token-usage" => (MinTokenW, MinTokenH),
        _ => (1, 1),
    };
}
