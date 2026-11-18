using ScreenMate.Core.Settings;

namespace ScreenMate.Core.Tests;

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
}
