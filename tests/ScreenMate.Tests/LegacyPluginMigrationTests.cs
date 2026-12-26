using ScreenMate.Core.Settings;
using ScreenMate.Plugins;
using Xunit;

namespace ScreenMate.Tests;

public sealed class LegacyPluginMigrationTests
{
    private static LayoutItem Item(string id, double x, double y, double w, double h) => new()
    {
        PluginId = id,
        X = x,
        Y = y,
        W = w,
        H = h,
    };

    [Fact]
    public void 只有月历的布局_改名为时间并保留位置()
    {
        var settings = new AppSettings
        {
            LayoutMode = LayoutModes.Free,
            Layout = new List<LayoutItem> { Item("weather", 0.6, 0.1, 0.3, 0.8), Item("calendar", 0.1, 0.1, 0.4, 0.8) },
        };

        LegacyPluginMigration.Apply(settings);

        Assert.Equal(2, settings.Layout.Count);
        Assert.Equal("weather", settings.Layout[0].PluginId);
        var clock = Assert.Single(settings.Layout, i => i.PluginId == "clock");
        Assert.Equal(0.1, clock.X);
        Assert.Equal(0.4, clock.W);
        Assert.DoesNotContain(settings.Layout, i => i.PluginId == "calendar");
    }

    [Fact]
    public void 时钟与月历同时在布局里_合并成一张并取面积更大的那块()
    {
        var settings = new AppSettings
        {
            LayoutMode = LayoutModes.Free,
            Layout = new List<LayoutItem>
            {
                Item("clock", 0.0, 0.0, 0.3, 0.2),
                Item("token-usage", 0.0, 0.2, 0.3, 0.4),
                Item("calendar", 0.3, 0.0, 0.4, 0.6),
            },
        };

        LegacyPluginMigration.Apply(settings);

        Assert.Equal(2, settings.Layout.Count);
        Assert.Equal("clock", settings.Layout[0].PluginId);
        Assert.Equal("token-usage", settings.Layout[1].PluginId);
        var clock = Assert.Single(settings.Layout, i => i.PluginId == "clock");
        Assert.Equal(0.3, clock.X);
        Assert.Equal(0.4, clock.W);
        Assert.Equal(0.6, clock.H);
    }

    [Fact]
    public void 时钟位置更大时保留时钟的几何_只删掉月历条目()
    {
        var settings = new AppSettings
        {
            Layout = new List<LayoutItem>
            {
                Item("calendar", 0.0, 0.0, 0.2, 0.2),
                Item("clock", 0.0, 0.0, 0.5, 0.5),
                Item("weather", 0.5, 0.0, 0.5, 0.5),
            },
        };

        LegacyPluginMigration.Apply(settings);

        Assert.Equal(2, settings.Layout.Count);
        var clock = Assert.Single(settings.Layout, i => i.PluginId == "clock");
        Assert.Equal(0.5, clock.W);
        Assert.Equal("weather", settings.Layout[1].PluginId);
    }

    [Fact]
    public void 顺序_禁用列表与场景里的月历都迁到时间并去重()
    {
        var settings = new AppSettings
        {
            PluginOrder = new List<string> { "calendar", "weather", "clock", "calendar" },
            DisabledPlugins = new List<string> { "calendar", "my-plugin" },
            Scenes = new List<Scene>
            {
                new() { Name = "休息", PluginIds = new List<string> { "calendar", "weather" } },
                new() { Name = "工作", PluginIds = new List<string> { "clock", "calendar", "sysmon" } },
            },
        };

        LegacyPluginMigration.Apply(settings);

        Assert.Equal(new[] { "clock", "weather" }, settings.PluginOrder);
        Assert.Equal(new[] { "my-plugin" }, settings.DisabledPlugins);
        Assert.Equal(new[] { "clock", "weather" }, settings.Scenes[0].PluginIds);
        Assert.Equal(new[] { "clock", "sysmon" }, settings.Scenes[1].PluginIds);
    }

    [Fact]
    public void 迁移幂等_重复调用结果一致()
    {
        var settings = new AppSettings
        {
            Layout = new List<LayoutItem>
            {
                Item("clock", 0.0, 0.0, 0.3, 0.2),
                Item("calendar", 0.3, 0.0, 0.4, 0.6),
            },
            PluginOrder = new List<string> { "calendar", "clock", "weather" },
        };

        LegacyPluginMigration.Apply(settings);
        var once = System.Text.Json.JsonSerializer.Serialize(settings, SettingsJson.Options);
        LegacyPluginMigration.Apply(settings);
        Assert.Equal(once, System.Text.Json.JsonSerializer.Serialize(settings, SettingsJson.Options));
    }

    [Fact]
    public void 插件设置文件_把月历的农历与节日开关迁到时间且不覆盖已有值()
    {
        var dir = Path.Combine(Path.GetTempPath(), "screenmate-plugin-settings-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var store = new PluginSettingsStore(dir);
            File.WriteAllText(Path.Combine(dir, "calendar.json"), "{\"showHolidays\":false,\"showLunar\":true}");
            File.WriteAllText(Path.Combine(dir, "clock.json"), "{\"style\":\"flip\",\"showLunar\":false}");

            store.MigrateLegacyCalendarSettings();

            var clock = store.Load("clock");
            Assert.False(clock["showHolidays"].GetBoolean());
            Assert.False(clock["showLunar"].GetBoolean());
            Assert.Equal("flip", clock["style"].GetString());
            Assert.Empty(store.Load("calendar"));

            // 幂等：旧文件已删除后再次调用不再改动。
            store.MigrateLegacyCalendarSettings();
            Assert.False(store.Load("clock")["showLunar"].GetBoolean());
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
