using System.Text.Json;
using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>默认仪表盘：几何 / 边界 / 两套布局 / 应用语义（docs/design/47）。</summary>
public sealed class DefaultDashboardTests
{
    private static readonly (int W, int H)[] LandscapeSizes =
    {
        (1920, 1080),
        (2560, 1080),
        (2560, 1440),
        (1920, 1200),
        (3440, 1440),
        (1600, 900),
        (1536, 864),
        (1366, 768),
        (1280, 720),
        (1024, 768),
        (1920, 1039),
        (1920, 1040),
    };

    [Fact]
    public void 标准布局_1920x1080_与设计稿一致()
    {
        var layout = DefaultDashboard.BuildLayout(1920, 1080);
        Assert.NotNull(layout);

        var byId = layout!.ToDictionary(i => i.PluginId);
        Assert.Equal(4, byId.Count);
        AssertPixels(byId["token-usage"], 1920, 1080, 24, 24, 576, 368);
        AssertPixels(byId["sysmon"], 1920, 1080, 24, 408, 576, 648);
        AssertPixels(byId["clock"], 1920, 1080, 616, 24, 639, 1032);
        AssertPixels(byId["weather"], 1920, 1080, 1271, 24, 625, 1032);
    }

    [Fact]
    public void 紧凑布局_1600x900_与设计稿一致()
    {
        var layout = DefaultDashboard.BuildLayout(1600, 900);
        Assert.NotNull(layout);

        var byId = layout!.ToDictionary(i => i.PluginId);
        AssertPixels(byId["clock"], 1600, 900, 24, 24, 506, 852);
        AssertPixels(byId["weather"], 1600, 900, 546, 24, 506, 852);
        AssertPixels(byId["token-usage"], 1600, 900, 1068, 24, 508, 372);
        AssertPixels(byId["sysmon"], 1600, 900, 1068, 412, 508, 464);
    }

    [Theory]
    [MemberData(nameof(LandscapeData))]
    public void 横向常见分辨率_全部卡片在界内互不重叠且满足最小尺寸(int w, int h)
    {
        var layout = DefaultDashboard.BuildLayout(w, h);
        Assert.NotNull(layout);
        Assert.Equal(4, layout!.Count);
        Assert.Equal(4, layout.Select(i => i.PluginId).Distinct().Count());

        foreach (var item in layout)
        {
            Assert.InRange(item.X, 0, 1);
            Assert.InRange(item.Y, 0, 1);
            Assert.True(item.W > 0 && item.H > 0);
            Assert.True(item.X + item.W <= 1 + 1e-9, $"{item.PluginId} 横向越界");
            Assert.True(item.Y + item.H <= 1 + 1e-9, $"{item.PluginId} 纵向越界");

            var (minW, minH) = MinSize(item.PluginId);
            Assert.True(item.W * w >= minW - 1e-6, $"{item.PluginId} 宽度低于 minSize");
            Assert.True(item.H * h >= minH - 1e-6, $"{item.PluginId} 高度低于 minSize");

            // 归一化前是整数 CSS 像素：乘以视口尺寸应落回整数。
            Assert.Equal(Math.Round(item.X * w), item.X * w, 6);
            Assert.Equal(Math.Round(item.Y * h), item.Y * h, 6);
            Assert.Equal(Math.Round(item.W * w), item.W * w, 6);
            Assert.Equal(Math.Round(item.H * h), item.H * h, 6);
        }

        for (var i = 0; i < layout.Count; i++)
        {
            for (var j = i + 1; j < layout.Count; j++)
            {
                Assert.False(Overlaps(layout[i], layout[j], w, h), $"{layout[i].PluginId} 与 {layout[j].PluginId} 重叠");
            }
        }
    }

    public static IEnumerable<object[]> LandscapeData()
        => LandscapeSizes.Select(s => new object[] { s.W, s.H });

    [Fact]
    public void 阈值两侧_1039走紧凑三列_1040走标准四卡()
    {
        var compact = DefaultDashboard.BuildLayout(1920, 1039)!.ToDictionary(i => i.PluginId);
        var standard = DefaultDashboard.BuildLayout(1920, 1040)!.ToDictionary(i => i.PluginId);

        // 紧凑：clock（时间）与 weather 同为全高、token 与 sysmon 同列在右侧。
        Assert.Equal(compact["clock"].Y, compact["weather"].Y, 9);
        Assert.True(compact["clock"].H > compact["token-usage"].H);
        Assert.Equal(compact["token-usage"].X, compact["sysmon"].X, 9);
        Assert.True(compact["token-usage"].X > compact["weather"].X);

        // 标准：token 在 sysmon 上方同列；clock（时间）占中列全高；weather 占右列全高。
        Assert.Equal(standard["token-usage"].X, standard["sysmon"].X, 9);
        Assert.True(standard["sysmon"].Y > standard["token-usage"].Y);
        Assert.Equal(standard["clock"].Y, standard["weather"].Y, 9);
        Assert.Equal(992.0 / 1040, standard["weather"].H, 6);
        Assert.Equal(992.0 / 1040, standard["clock"].H, 6);
    }

    [Theory]
    [InlineData(1080, 1920)]
    [InlineData(1200, 1200)]
    [InlineData(800, 600)]
    [InlineData(900, 1400)]
    public void 竖屏或过小视口回退固定网格(int w, int h)
    {
        Assert.Null(DefaultDashboard.BuildLayout(w, h));

        var settings = new AppSettings
        {
            LayoutMode = LayoutModes.Free,
            Layout = new List<LayoutItem> { new() { PluginId = "clock", W = 0.5, H = 0.5 } },
        };
        DefaultDashboard.Apply(settings, w, h);
        Assert.Equal(LayoutModes.Grid, settings.LayoutMode);
        Assert.Empty(settings.Layout);
    }

    [Fact]
    public void Css视口按DPI换算_缺省回退1920x1080()
    {
        var screen = new DisplayInfo("id", "屏", new ScreenRect(0, 0, 2560, 1440), IsPrimary: false, Dpi: 120);
        var css = DefaultDashboard.CssViewport(screen);
        Assert.Equal(2048, css.Width, 6);
        Assert.Equal(1152, css.Height, 6);

        var noDpi = DefaultDashboard.CssViewport(new DisplayInfo("id", "屏", new ScreenRect(0, 0, 1920, 1080), false, Dpi: 0));
        Assert.Equal(1920, noDpi.Width, 6);
        Assert.Equal(1080, noDpi.Height, 6);

        var fallback = DefaultDashboard.CssViewport(null);
        Assert.Equal(DefaultDashboard.FallbackCssWidth, fallback.Width);
        Assert.Equal(DefaultDashboard.FallbackCssHeight, fallback.Height);
    }

    [Fact]
    public void Apply写入默认外观布局与内置插件顺序_保留壁纸与第三方插件()
    {
        var settings = new AppSettings
        {
            LayoutMode = LayoutModes.Grid,
            PluginOrder = new List<string> { "my-plugin", "sysmon" },
            DisabledPlugins = new List<string> { "my-plugin", "clock", "weather" },
            WallpaperNetworkSource = WallpaperNetworkSource.None,
            WallpaperPath = @"C:\pics",
            DashboardSkin = DashboardSkins.Cockpit,
        };

        DefaultDashboard.Apply(settings, 1920, 1080);

        Assert.Equal(DashboardSkins.Standard, settings.DashboardSkin);
        Assert.Equal(LayoutModes.Free, settings.LayoutMode);
        Assert.Equal(4, settings.Layout.Count);
        Assert.Equal(DefaultDashboard.BuiltInPluginIds.ToArray(), settings.PluginOrder.ToArray());
        Assert.Equal(new[] { "my-plugin" }, settings.DisabledPlugins);
        Assert.Equal(WallpaperNetworkSource.None, settings.WallpaperNetworkSource);
        Assert.Equal(@"C:\pics", settings.WallpaperPath);

        Assert.Equal(76, settings.DashboardCardOpacity);
        Assert.Equal(30, settings.DashboardCardBlur);
        Assert.True(settings.DashboardCardBorder);
        Assert.True(settings.DashboardCardSmartColor);
        Assert.True(settings.DashboardBlur);
    }

    [Fact]
    public void Apply幂等_重复调用结果一致()
    {
        var first = new AppSettings();
        DefaultDashboard.Apply(first, 1600, 900);
        var snapshot = JsonSerializer.Serialize(first, SettingsJson.Options);

        DefaultDashboard.Apply(first, 1600, 900);

        Assert.Equal(snapshot, JsonSerializer.Serialize(first, SettingsJson.Options));
    }

    [Fact]
    public void ApplyFresh额外启用必应每日一图壁纸()
    {
        var fresh = new AppSettings();
        DefaultDashboard.ApplyFresh(fresh, 1920, 1080);
        Assert.Equal(WallpaperNetworkSource.BingDaily, fresh.WallpaperNetworkSource);
        Assert.Equal(LayoutModes.Free, fresh.LayoutMode);

        // 普通 Apply 不动已有壁纸（含用户主动清空壁纸的情况）。
        var cleared = new AppSettings { WallpaperNetworkSource = WallpaperNetworkSource.None };
        DefaultDashboard.Apply(cleared, 1920, 1080);
        Assert.Equal(WallpaperNetworkSource.None, cleared.WallpaperNetworkSource);
    }

    [Fact]
    public void 已有设置文件里的旧外观值不会被新默认迁移()
    {
        // v1.29.x 写出的设置文件（字段齐全，旧默认 90 / 30 / 显示 / 智能关）。
        var json = """
        {
          "DashboardCardOpacity": 90,
          "DashboardCardBlur": 30,
          "DashboardCardBorder": true,
          "DashboardCardSmartColor": false
        }
        """;

        var loaded = JsonSerializer.Deserialize<AppSettings>(json, SettingsJson.Options);
        Assert.NotNull(loaded);
        var resolved = CardAppearance.Resolve(loaded!);
        Assert.Equal(90, resolved.OpacityPercent);
        Assert.Equal(30, resolved.BlurPx);
        Assert.True(resolved.Border);
        Assert.False(resolved.SmartColor);
    }

    private static void AssertPixels(LayoutItem item, int w, int h, double x, double y, double width, double height)
    {
        Assert.Equal(x, item.X * w, 6);
        Assert.Equal(y, item.Y * h, 6);
        Assert.Equal(width, item.W * w, 6);
        Assert.Equal(height, item.H * h, 6);
    }

    private static bool Overlaps(LayoutItem a, LayoutItem b, int w, int h)
    {
        var ax = a.X * w;
        var ay = a.Y * h;
        var aw = a.W * w;
        var ah = a.H * h;
        var bx = b.X * w;
        var by = b.Y * h;
        var bw = b.W * w;
        var bh = b.H * h;
        return ax < bx + bw - 1e-6 && bx < ax + aw - 1e-6 && ay < by + bh - 1e-6 && by < ay + ah - 1e-6;
    }

    private static (int MinW, int MinH) MinSize(string id) => id switch
    {
        "clock" => (160, 120),
        "weather" => (120, 80),
        "sysmon" => (180, 160),
        "token-usage" => (160, 120),
        _ => throw new InvalidOperationException(id),
    };
}
