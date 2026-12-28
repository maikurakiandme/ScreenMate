using ScreenMate.Core.Display;

namespace ScreenMate.Core.Settings;

/// <summary>官方内容预设的说明（列表展示用）。</summary>
/// <param name="Id">稳定 id（写进 <see cref="AppSettings.ActiveSceneId" />）。</param>
/// <param name="Name">显示名。</param>
/// <param name="Description">一句话说明。</param>
public sealed record OfficialSceneInfo(string Id, string Name, string Description);

/// <summary>
/// 官方自带的内容预设目录（纯逻辑，有单测；docs/design/48-cockpit-skin.md）。
///
/// <para>官方预设不写进用户 <see cref="AppSettings.Scenes" /> —— 它们由本目录提供，
/// 设置页与 <c>--scene</c> 都能解析；应用时把快照写回当前设置（与用户预设同一条路径），
/// 但不可改名 / 删除 / 被「更新为当前」覆盖。</para>
/// </summary>
public static class OfficialScenes
{
    /// <summary>「舷窗」预设 id。</summary>
    public const string CockpitId = "official-cockpit";

    /// <summary>「舷窗」预设显示名。</summary>
    public const string CockpitName = "舷窗";

    /// <summary>驾驶舱皮肤的外观快照：64% 不透明度 / 16px 模糊 / 显示外框 / 关闭智能底色。</summary>
    public const int CockpitOpacityPercent = 64;

    /// <summary>驾驶舱皮肤的模糊半径。</summary>
    public const int CockpitBlurPx = 16;

    /// <summary>标准/紧凑布局分界高度（CSS px）。</summary>
    public const int StandardMinHeight = 1040;

    /// <summary>低于这个 CSS 视口不做驾驶舱自由布局（回退网格）。</summary>
    public const int MinLayoutWidth = 1024;

    /// <summary>低于这个 CSS 视口不做驾驶舱自由布局（回退网格）。</summary>
    public const int MinLayoutHeight = 600;

    /// <summary>竖屏判定阈值（宽 < 高 × 1.15 回退网格）。</summary>
    public const double PortraitAspectThreshold = 1.15;

    private const int MinClockW = 160;
    private const int MinClockH = 120;
    private const int MinWeatherW = 120;
    private const int MinWeatherH = 80;
    private const int MinSysmonW = 180;
    private const int MinSysmonH = 160;
    private const int MinTokenW = 160;
    private const int MinTokenH = 120;

    /// <summary>全部官方预设（顺序即设置页显示顺序）。</summary>
    public static IReadOnlyList<OfficialSceneInfo> All { get; } =
    [
        new(CockpitId, CockpitName, "科幻驾驶舱皮肤：四块仪表面板贴在两侧，中间留出窗外风景。"),
    ];

    /// <summary>是不是官方预设 id。</summary>
    public static bool IsOfficialId(string? id)
        => All.Any(o => string.Equals(o.Id, id?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>名字是不是被官方预设占用（用户预设不能重名）。</summary>
    public static bool IsReservedName(string? name)
        => All.Any(o => string.Equals(o.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>按 id 或名字查官方预设（找不到返回 null）；布局按给定副屏 CSS 视口生成。</summary>
    public static Scene? Find(string idOrName, DisplayInfo? screen)
    {
        var css = DefaultDashboard.CssViewport(screen);
        return Find(idOrName, css.Width, css.Height);
    }

    /// <summary>按 id 或名字查官方预设（找不到返回 null）；布局按 CSS 视口生成。</summary>
    public static Scene? Find(string idOrName, double cssWidth, double cssHeight)
    {
        var trimmed = idOrName?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        var info = All.FirstOrDefault(o =>
            string.Equals(o.Id, trimmed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(o.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        if (info is null)
        {
            return null;
        }

        return string.Equals(info.Id, CockpitId, StringComparison.OrdinalIgnoreCase)
            ? CreateCockpit(cssWidth, cssHeight)
            : null;
    }

    /// <summary>生成「舷窗」预设快照（布局按 CSS 视口算；竖屏 / 过小回退网格）。</summary>
    public static Scene CreateCockpit(double cssWidth, double cssHeight)
    {
        var layout = BuildCockpitLayout(cssWidth, cssHeight);
        return new Scene
        {
            Id = CockpitId,
            Name = CockpitName,
            DashboardColumns = 4,
            PluginIds = DefaultDashboard.BuiltInPluginIds.ToList(),
            PreserveWallpaper = true,
            Skin = DashboardSkins.Cockpit,
            CardOpacityPercent = CockpitOpacityPercent,
            CardBlurPx = CockpitBlurPx,
            CardBorder = true,
            CardSmartColor = false,
            LayoutMode = layout is null ? LayoutModes.Grid : LayoutModes.Free,
            Layout = layout ?? new List<LayoutItem>(),
        };
    }

    /// <summary>
    /// 驾驶舱布局（归一化 0..1）：左侧天气全高；右侧自上而下 时间 / Token 用量 / 系统监控；
    /// 中间完全留空给窗外的壁纸。竖屏 / 过小 / 排不下返回 <c>null</c>（回退固定网格）。
    /// </summary>
    public static List<LayoutItem>? BuildCockpitLayout(double cssWidth, double cssHeight)
    {
        if (!(cssWidth > 0) || !(cssHeight > 0))
        {
            return null;
        }

        if (cssWidth < MinLayoutWidth || cssHeight < MinLayoutHeight)
        {
            return null;
        }

        if (cssWidth < cssHeight * PortraitAspectThreshold)
        {
            return null;
        }

        var standard = cssHeight >= StandardMinHeight;
        var margin = 16;
        var gap = 12;
        var innerW = cssWidth - margin * 2;
        var innerH = cssHeight - margin * 2;

        var columnRatio = standard ? 0.25 : 0.27;
        var columnMin = standard ? 400 : 360;
        var columnMax = 600;
        var columnW = Math.Clamp((int)Math.Round(innerW * columnRatio), columnMin, columnMax);

        var clockRatio = standard ? 0.20 : 0.19;
        var clockMin = standard ? 200 : 160;
        var clockMax = 260;
        var clockH = Math.Clamp((int)Math.Round(innerH * clockRatio), clockMin, clockMax);

        var tokenRatio = standard ? 0.36 : 0.39;
        var tokenMin = standard ? 360 : 340;
        var tokenMax = standard ? 480 : 420;
        var tokenH = Math.Clamp((int)Math.Round(innerH * tokenRatio), tokenMin, tokenMax);

        var sysmonH = (int)Math.Round(innerH - clockH - tokenH - gap * 2);
        var weatherH = (int)Math.Round(innerH);

        if (columnW < MinSysmonW || columnW < MinClockW || columnW < MinWeatherW || columnW < MinTokenW)
        {
            return null;
        }

        if (clockH < MinClockH || tokenH < MinTokenH || sysmonH < MinSysmonH || weatherH < MinWeatherH)
        {
            return null;
        }

        var leftX = margin;
        var rightX = (int)Math.Round(cssWidth - margin - columnW);
        var topY = margin;

        var rects = new (string Id, int X, int Y, int W, int H)[]
        {
            ("clock", rightX, topY, columnW, clockH),
            ("token-usage", rightX, topY + clockH + gap, columnW, tokenH),
            ("sysmon", rightX, topY + clockH + gap + tokenH + gap, columnW, sysmonH),
            ("weather", leftX, topY, columnW, weatherH),
        };

        // 边界与最小尺寸自检：任何一项不满足就回退网格（绝不产出重叠 / 越界布局）。
        foreach (var rect in rects)
        {
            if (rect.X < 0 || rect.Y < 0 || rect.X + rect.W > cssWidth || rect.Y + rect.H > cssHeight)
            {
                return null;
            }
        }

        // 左列（天气）右缘不得超过右列（三张卡）左缘。
        if (rects[3].X + rects[3].W > rects[0].X)
        {
            return null;
        }

        var minSizes = new Dictionary<string, (int W, int H)>(StringComparer.OrdinalIgnoreCase)
        {
            ["clock"] = (MinClockW, MinClockH),
            ["weather"] = (MinWeatherW, MinWeatherH),
            ["sysmon"] = (MinSysmonW, MinSysmonH),
            ["token-usage"] = (MinTokenW, MinTokenH),
        };
        foreach (var rect in rects)
        {
            var min = minSizes[rect.Id];
            if (rect.W < min.W || rect.H < min.H)
            {
                return null;
            }
        }

        return rects
            .Select(r => new LayoutItem
            {
                PluginId = r.Id,
                X = r.X / cssWidth,
                Y = r.Y / cssHeight,
                W = r.W / cssWidth,
                H = r.H / cssHeight,
            })
            .ToList();
    }
}
