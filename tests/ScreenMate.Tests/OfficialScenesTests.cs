using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// 官方内容预设「舷窗」（docs/design/48）：布局几何 / 预设快照 / 解析与回退。
/// 布局按副屏 CSS 视口生成（归一化比例），中间必须留出连续的风景区域。
/// </summary>
public class OfficialScenesTests
{
    [Theory]
    [InlineData(1366, 768)]
    [InlineData(1600, 900)]
    [InlineData(1920, 1080)]
    [InlineData(1920, 1200)]
    [InlineData(2560, 1080)]
    [InlineData(2560, 1440)]
    [InlineData(3440, 1440)]
    public void 横屏布局含四张卡_不重叠且在边界内(double w, double h)
    {
        var layout = OfficialScenes.BuildCockpitLayout(w, h);
        Assert.NotNull(layout);
        Assert.Equal(4, layout!.Count);
        Assert.Equal(
            new[] { "clock", "token-usage", "sysmon", "weather" },
            layout.Select(i => i.PluginId).ToArray());

        foreach (var item in layout)
        {
            Assert.InRange(item.X, 0, 1);
            Assert.InRange(item.Y, 0, 1);
            Assert.True(item.W > 0 && item.H > 0);
            Assert.True(item.X + item.W <= 1.0000001, $"{item.PluginId} 越界（右）");
            Assert.True(item.Y + item.H <= 1.0000001, $"{item.PluginId} 越界（下）");
        }

        for (var i = 0; i < layout.Count; i++)
        {
            for (var j = i + 1; j < layout.Count; j++)
            {
                Assert.False(Overlaps(layout[i], layout[j], w, h), $"{layout[i].PluginId} 与 {layout[j].PluginId} 重叠");
            }
        }
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(1600, 900)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    public void 中间留出风景区域_且天气在左列全高(double w, double h)
    {
        var layout = OfficialScenes.BuildCockpitLayout(w, h)!;
        var right = layout.Where(i => i.PluginId != "weather").ToList();
        var weather = layout.Single(i => i.PluginId == "weather");

        // 三张卡在右列对齐（同 x / 同宽）。
        var rightX = right[0].X;
        var rightW = right[0].W;
        foreach (var item in right)
        {
            Assert.Equal(rightX, item.X, 6);
            Assert.Equal(rightW, item.W, 6);
        }

        // 天气 = 左列全高（贴左边距 16px；右列贴右边距，两列对称）。
        const double margin = 16;
        Assert.Equal(1 - weather.Y - weather.H, weather.Y, 6);
        Assert.Equal(margin / w, weather.X, 6);
        Assert.Equal(margin / w, 1 - rightX - rightW, 6);
        Assert.True(weather.X < rightX, "天气应在左列、三张卡应在右列");

        // 中间留白：天气右缘到右列左缘之间的连续宽度 ≥ 35% 屏宽。
        var gap = (rightX - (weather.X + weather.W)) * w;
        Assert.True(gap >= w * 0.35, $"中间留白只有 {gap:F0}px（{w}x{h}）");
    }

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(1600, 900)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    public void 每张卡不小于插件最小尺寸(double w, double h)
    {
        var layout = OfficialScenes.BuildCockpitLayout(w, h)!;
        var min = new Dictionary<string, (double W, double H)>
        {
            ["clock"] = (160, 120),
            ["weather"] = (120, 80),
            ["sysmon"] = (180, 160),
            ["token-usage"] = (160, 120),
        };
        foreach (var item in layout)
        {
            var size = min[item.PluginId];
            Assert.True(item.W * w >= size.W - 0.001, $"{item.PluginId} 宽不足");
            Assert.True(item.H * h >= size.H - 0.001, $"{item.PluginId} 高不足");
        }
    }

    [Theory]
    [InlineData(1080, 1920)]
    [InlineData(1200, 1920)]
    [InlineData(800, 600)]
    [InlineData(1024, 600)]
    public void 竖屏或过小回退网格(double w, double h)
    {
        Assert.Null(OfficialScenes.BuildCockpitLayout(w, h));
        var scene = OfficialScenes.CreateCockpit(w, h);
        Assert.Equal(LayoutModes.Grid, scene.LayoutMode);
        Assert.Empty(scene.Layout);
        Assert.Equal(DashboardSkins.Cockpit, scene.Skin);
    }

    [Fact]
    public void 预设快照字段完整()
    {
        var scene = OfficialScenes.Find(OfficialScenes.CockpitId, 1920, 1080);
        Assert.NotNull(scene);
        Assert.Equal(OfficialScenes.CockpitId, scene!.Id);
        Assert.Equal(OfficialScenes.CockpitName, scene.Name);
        Assert.Equal(DashboardSkins.Cockpit, scene.Skin);
        Assert.True(scene.PreserveWallpaper);
        Assert.Equal(OfficialScenes.CockpitOpacityPercent, scene.CardOpacityPercent);
        Assert.Equal(OfficialScenes.CockpitBlurPx, scene.CardBlurPx);
        Assert.True(scene.CardBorder);
        Assert.False(scene.CardSmartColor);
        Assert.Equal(new[] { "clock", "weather", "sysmon", "token-usage" }, scene.PluginIds);
        Assert.Equal(LayoutModes.Free, scene.LayoutMode);
        Assert.Equal(4, scene.Layout.Count);
    }

    [Fact]
    public void 按名字与id都能找到_不存在返回空()
    {
        Assert.NotNull(OfficialScenes.Find("舷窗", 1920, 1080));
        Assert.NotNull(OfficialScenes.Find("OFFICIAL-COCKPIT", 1920, 1080));
        Assert.Null(OfficialScenes.Find("工作", 1920, 1080));
        Assert.Null(OfficialScenes.Find("", 1920, 1080));
        Assert.True(OfficialScenes.IsReservedName("舷窗"));
        Assert.False(OfficialScenes.IsReservedName("工作"));
    }

    [Fact]
    public void 应用官方预设_写回皮肤外观与布局_保留壁纸与第三方插件状态()
    {
        var settings = new AppSettings
        {
            WallpaperPath = "my.jpg",
            WallpaperNetworkSource = WallpaperNetworkSource.BingDaily,
            WallpaperIntervalSeconds = 90,
            DashboardSkin = DashboardSkins.Standard,
            DisabledPlugins = new List<string> { "third-party" },
            LayoutMode = LayoutModes.Grid,
        };

        var scene = OfficialScenes.CreateCockpit(1920, 1080);
        scene.ApplyTo(settings, new[] { "clock", "weather", "sysmon", "token-usage", "third-party" });

        Assert.Equal(DashboardSkins.Cockpit, settings.DashboardSkin);
        Assert.Equal(64, settings.DashboardCardOpacity);
        Assert.Equal(16, settings.DashboardCardBlur);
        Assert.False(settings.DashboardCardSmartColor);
        Assert.True(settings.DashboardCardBorder);
        Assert.Equal(LayoutModes.Free, settings.LayoutMode);
        Assert.Equal(4, settings.Layout.Count);
        Assert.Equal(OfficialScenes.CockpitId, settings.ActiveSceneId);

        // 壁纸保留（皮肤不替用户换窗外风景）；第三方插件按白名单隐藏。
        Assert.Equal("my.jpg", settings.WallpaperPath);
        Assert.Equal(WallpaperNetworkSource.BingDaily, settings.WallpaperNetworkSource);
        Assert.Equal(90, settings.WallpaperIntervalSeconds);
        Assert.Contains("third-party", settings.DisabledPlugins);
    }

    [Fact]
    public void 皮肤id归一化_未知值回到标准()
    {
        Assert.Equal(DashboardSkins.Standard, DashboardSkins.Normalize(null));
        Assert.Equal(DashboardSkins.Standard, DashboardSkins.Normalize(""));
        Assert.Equal(DashboardSkins.Standard, DashboardSkins.Normalize("neon"));
        Assert.Equal(DashboardSkins.Cockpit, DashboardSkins.Normalize("cockpit"));
        Assert.Equal(DashboardSkins.Cockpit, DashboardSkins.Normalize(" Cockpit "));
    }

    private static bool Overlaps(LayoutItem a, LayoutItem b, double w, double h)
    {
        var ax1 = a.X;
        var ay1 = a.Y;
        var ax2 = a.X + a.W;
        var ay2 = a.Y + a.H;
        var bx1 = b.X;
        var by1 = b.Y;
        var bx2 = b.X + b.W;
        var by2 = b.Y + b.H;
        const double eps = 1e-9;
        return ax1 + eps < bx2 && bx1 + eps < ax2 && ay1 + eps < by2 && by1 + eps < ay2;
    }
}
