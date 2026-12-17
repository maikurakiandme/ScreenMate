using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// 布局保存时的合并规则（docs/design/13 + docs/design/23 §4.8）：
/// 页面只能报「现在渲染出来的卡片」，所以要区分两种「缺席」——
/// 用户明确禁用（位置该清）vs 只是这次没渲染出来（位置要留）。
/// </summary>
public class LayoutItemMergeTests
{
    private static LayoutItem Item(string id, double x = 0.1) => new() { PluginId = id, X = x, Y = 0.1, W = 0.2, H = 0.2 };

    [Fact]
    public void Merge_KeepsPositionOfPluginThatIsNotRenderedThisTime()
    {
        var incoming = new List<LayoutItem> { Item("clock") };
        var existing = new List<LayoutItem> { Item("clock"), Item("weather", 0.5) };

        var merged = LayoutItemMerge.Merge(
            incoming,
            existing,
            installedPluginIds: new[] { "clock", "weather" },
            disabledPluginIds: Array.Empty<string>());

        Assert.Equal(2, merged.Count);
        Assert.Contains(merged, i => i.PluginId == "weather" && Math.Abs(i.X - 0.5) < 0.001);
    }

    [Fact]
    public void Merge_DropsPositionOfPluginUserExplicitlyDisabled()
    {
        var incoming = new List<LayoutItem> { Item("clock") };
        var existing = new List<LayoutItem> { Item("clock"), Item("weather") };

        var merged = LayoutItemMerge.Merge(
            incoming,
            existing,
            installedPluginIds: new[] { "clock", "weather" },
            disabledPluginIds: new[] { "weather" });

        Assert.Single(merged);
        Assert.Equal("clock", merged[0].PluginId);
    }

    [Fact]
    public void Merge_DropsPositionOfUninstalledPlugin()
    {
        var incoming = new List<LayoutItem> { Item("clock") };
        var existing = new List<LayoutItem> { Item("clock"), Item("gone") };

        var merged = LayoutItemMerge.Merge(
            incoming,
            existing,
            installedPluginIds: new[] { "clock" },
            disabledPluginIds: Array.Empty<string>());

        Assert.Single(merged);
        Assert.Equal("clock", merged[0].PluginId);
    }

    [Fact]
    public void Merge_AlwaysKeepsWallpaper()
    {
        var incoming = new List<LayoutItem> { Item("clock") };
        var existing = new List<LayoutItem> { Item("clock"), Item(LayoutItemMerge.WallpaperId) };

        var merged = LayoutItemMerge.Merge(
            incoming,
            existing,
            installedPluginIds: new[] { "clock" },
            disabledPluginIds: Array.Empty<string>());

        Assert.Equal(2, merged.Count);
        Assert.Contains(merged, i => i.PluginId == LayoutItemMerge.WallpaperId);
    }

    [Fact]
    public void Merge_DoesNotDuplicateEntriesAlreadyPresent()
    {
        var incoming = new List<LayoutItem> { Item("clock") };
        var existing = new List<LayoutItem> { Item("clock", 0.9) };

        var merged = LayoutItemMerge.Merge(
            incoming,
            existing,
            installedPluginIds: new[] { "clock" },
            disabledPluginIds: Array.Empty<string>());

        Assert.Single(merged);
        Assert.Equal("clock", merged[0].PluginId);
    }

    [Fact]
    public void Merge_IsCaseInsensitiveOnPluginIds()
    {
        var incoming = new List<LayoutItem> { Item("Clock") };
        var existing = new List<LayoutItem> { Item("clock"), Item("WEATHER") };

        var merged = LayoutItemMerge.Merge(
            incoming,
            existing,
            installedPluginIds: new[] { "CLOCK", "weather" },
            disabledPluginIds: Array.Empty<string>());

        Assert.Equal(2, merged.Count);
        Assert.Contains(merged, i => string.Equals(i.PluginId, "WEATHER", StringComparison.OrdinalIgnoreCase));
    }
}
