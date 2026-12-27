using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

public class SceneTests
{
    private static AppSettings NewSettings() => new()
    {
        DashboardColumns = 2,
        WallpaperPath = "old.jpg",
        WallpaperIntervalSeconds = 60,
        WallpaperOrder = WallpaperOrder.Random,
        WallpaperFit = WallpaperFit.Contain,
        DisabledPlugins = new List<string> { "x" },
        PluginOrder = new List<string> { "x" },
    };

    [Fact]
    public void CreateFrom_SnapshotsCurrentSettings()
    {
        var settings = NewSettings();
        var scene = Scene.CreateFrom(settings, "工作", new[] { "clock", "sysmon" });

        Assert.Equal("工作", scene.Name);
        Assert.Equal(2, scene.DashboardColumns);
        Assert.Equal("old.jpg", scene.WallpaperPath);
        Assert.Equal(60, scene.WallpaperIntervalSeconds);
        Assert.Equal(WallpaperOrder.Random, scene.WallpaperOrder);
        Assert.Equal(WallpaperFit.Contain, scene.WallpaperFit);
        Assert.Equal(new[] { "clock", "sysmon" }, scene.PluginIds);
    }

    [Fact]
    public void UpdateFrom_KeepsIdAndName_RefreshesSnapshot()
    {
        var scene = Scene.CreateFrom(NewSettings(), "工作", new[] { "clock" });
        var id = scene.Id;

        var later = NewSettings();
        later.DashboardColumns = 4;
        later.WallpaperPath = "new.png";
        scene.UpdateFrom(later, new[] { "clock", "todo" });

        Assert.Equal(id, scene.Id);
        Assert.Equal("工作", scene.Name);
        Assert.Equal(4, scene.DashboardColumns);
        Assert.Equal("new.png", scene.WallpaperPath);
        Assert.Equal(new[] { "clock", "todo" }, scene.PluginIds);
    }

    [Fact]
    public void ApplyTo_CopiesSnapshotIntoSettings()
    {
        var scene = Scene.CreateFrom(NewSettings(), "休息", new[] { "calendar" });
        var target = new AppSettings();

        scene.ApplyTo(target, new[] { "calendar" });

        Assert.Equal(scene.DashboardColumns, target.DashboardColumns);
        Assert.Equal("old.jpg", target.WallpaperPath);
        Assert.Equal(60, target.WallpaperIntervalSeconds);
        Assert.Equal(WallpaperOrder.Random, target.WallpaperOrder);
        Assert.Equal(WallpaperFit.Contain, target.WallpaperFit);
    }

    [Fact]
    public void ApplyTo_UsesWhitelist_UnlistedPluginsAreDisabled()
    {
        var scene = Scene.CreateFrom(NewSettings(), "专注", new[] { "countdown", "clock" });
        var target = NewSettings();

        scene.ApplyTo(target, new[] { "clock", "countdown", "calendar", "todo", "weather" });

        // 白名单：没列出的一律禁用。
        Assert.Equal(new[] { "calendar", "todo", "weather" }, target.DisabledPlugins.OrderBy(x => x));
        // 顺序按场景列表保持。
        Assert.Equal(new[] { "countdown", "clock" }, target.PluginOrder);
    }

    [Fact]
    public void ApplyTo_SkipsUninstalledPlugins()
    {
        var scene = Scene.CreateFrom(NewSettings(), "工作", new[] { "clock", "gone-plugin", "todo" });
        var target = new AppSettings();

        scene.ApplyTo(target, new[] { "clock", "todo" });

        Assert.Equal(new[] { "clock", "todo" }, target.PluginOrder);
        Assert.Empty(target.DisabledPlugins);
    }

    [Fact]
    public void ApplyTo_IgnoresBlankAndDuplicateIds()
    {
        var scene = new Scene
        {
            Name = "x",
            PluginIds = new List<string> { "clock", "", "CLOCK", "todo" },
        };
        var target = new AppSettings();

        scene.ApplyTo(target, new[] { "clock", "todo" });

        Assert.Equal(new[] { "clock", "todo" }, target.PluginOrder);
    }

    [Fact]
    public void ApplyTo_SetsActiveSceneId()
    {
        var scene = Scene.CreateFrom(NewSettings(), "工作", new[] { "clock" });
        var target = new AppSettings();

        scene.ApplyTo(target, new[] { "clock" });

        Assert.Equal(scene.Id, target.ActiveSceneId);
    }

    [Fact]
    public void CreateFrom_SnapshotsSkinAppearanceAndLayout()
    {
        var settings = NewSettings();
        settings.DashboardSkin = DashboardSkins.Cockpit;
        settings.DashboardCardOpacity = 42;
        settings.DashboardCardBlur = 12;
        settings.DashboardCardBorder = false;
        settings.DashboardCardSmartColor = false;
        settings.LayoutMode = LayoutModes.Free;
        settings.Layout = new List<LayoutItem>
        {
            new() { PluginId = "clock", X = 0.1, Y = 0.2, W = 0.3, H = 0.4 },
        };

        var scene = Scene.CreateFrom(settings, "驾驶舱", new[] { "clock" });

        Assert.Equal(DashboardSkins.Cockpit, scene.Skin);
        Assert.Equal(42, scene.CardOpacityPercent);
        Assert.Equal(12, scene.CardBlurPx);
        Assert.False(scene.CardBorder);
        Assert.False(scene.CardSmartColor);
        Assert.Equal(LayoutModes.Free, scene.LayoutMode);
        Assert.Single(scene.Layout);
        Assert.Equal(0.1, scene.Layout[0].X);

        // 快照必须是拷贝：改原设置不影响场景里的布局。
        settings.Layout[0].X = 0.9;
        Assert.Equal(0.1, scene.Layout[0].X);
    }

    [Fact]
    public void ApplyTo_WritesSkinAppearanceAndLayout()
    {
        var scene = Scene.CreateFrom(NewSettings(), "驾驶舱", new[] { "clock" });
        scene.Skin = DashboardSkins.Cockpit;
        scene.CardOpacityPercent = 64;
        scene.CardBlurPx = 16;
        scene.CardBorder = true;
        scene.CardSmartColor = false;
        scene.LayoutMode = LayoutModes.Free;
        scene.Layout = new List<LayoutItem>
        {
            new() { PluginId = "clock", X = 0.1, Y = 0.2, W = 0.3, H = 0.4 },
        };

        var target = new AppSettings();
        scene.ApplyTo(target, new[] { "clock" });

        Assert.Equal(DashboardSkins.Cockpit, target.DashboardSkin);
        Assert.Equal(64, target.DashboardCardOpacity);
        Assert.Equal(16, target.DashboardCardBlur);
        Assert.True(target.DashboardBlur);
        Assert.True(target.DashboardCardBorder);
        Assert.False(target.DashboardCardSmartColor);
        Assert.Equal(LayoutModes.Free, target.LayoutMode);
        Assert.Single(target.Layout);
        Assert.Equal("clock", target.Layout[0].PluginId);
    }

    [Fact]
    public void ApplyTo_PreserveWallpaper_LeavesWallpaperUntouched()
    {
        var target = new AppSettings
        {
            WallpaperPath = "keep.jpg",
            WallpaperNetworkSource = WallpaperNetworkSource.BirdPaperScenery,
            WallpaperIntervalSeconds = 120,
            WallpaperOrder = WallpaperOrder.Random,
            WallpaperFit = WallpaperFit.Contain,
        };
        var scene = Scene.CreateFrom(NewSettings(), "舷窗", new[] { "clock" });
        scene.PreserveWallpaper = true;

        scene.ApplyTo(target, new[] { "clock" });

        Assert.Equal("keep.jpg", target.WallpaperPath);
        Assert.Equal(WallpaperNetworkSource.BirdPaperScenery, target.WallpaperNetworkSource);
        Assert.Equal(120, target.WallpaperIntervalSeconds);
        Assert.Equal(WallpaperOrder.Random, target.WallpaperOrder);
        Assert.Equal(WallpaperFit.Contain, target.WallpaperFit);
    }

    [Fact]
    public void ApplyTo_LegacySceneWithoutLayout_KeepsCurrentLayout_AndResetsSkin()
    {
        // 旧版本存的场景没有 Skin / 外观 / 布局字段：反序列化后落到默认值。
        var legacy = new Scene { Name = "旧预设", PluginIds = new List<string> { "clock" } };
        var target = new AppSettings
        {
            DashboardSkin = DashboardSkins.Cockpit,
            DashboardCardOpacity = 20,
            LayoutMode = LayoutModes.Free,
            Layout = new List<LayoutItem> { new() { PluginId = "clock", X = 0.5, Y = 0.5, W = 0.2, H = 0.2 } },
        };

        legacy.ApplyTo(target, new[] { "clock" });

        // 皮肤 / 外观回到标准（不会残留驾驶舱外观）；布局保持当前不变（旧场景不掌控布局）。
        Assert.Equal(DashboardSkins.Standard, target.DashboardSkin);
        Assert.Equal(CardAppearance.DefaultOpacityPercent, target.DashboardCardOpacity);
        Assert.Equal(LayoutModes.Free, target.LayoutMode);
        Assert.Single(target.Layout);
        Assert.Equal(0.5, target.Layout[0].X);
    }
}
