using ScreenMate.Plugins;

namespace ScreenMate.Tests;

/// <summary>
/// 插件显示顺序（2026-12-04 下沉到 Plugins 层）。
/// 规则：按 PluginOrder 位置升序 → 不在 order 里的排最后 → 同位置按 id 字典序。
/// </summary>
public class PluginOrderResolverTests
{
    [Fact]
    public void Sort_FollowsUserOrder()
    {
        var sorted = PluginOrderResolver.Sort(
            new[] { "clock", "todo", "sysmon" },
            new[] { "todo", "clock", "sysmon" });

        Assert.Equal(new[] { "todo", "clock", "sysmon" }, sorted);
    }

    [Fact]
    public void Sort_UnknownIdsGoLast_OrderedById()
    {
        var sorted = PluginOrderResolver.Sort(
            new[] { "zeta", "clock", "alpha", "todo" },
            new[] { "todo" });

        // todo 在 order 里 → 第一；其余按 id 字典序（alpha < clock < zeta）。
        Assert.Equal(new[] { "todo", "alpha", "clock", "zeta" }, sorted);
    }

    [Fact]
    public void Sort_IsCaseInsensitive()
    {
        var sorted = PluginOrderResolver.Sort(
            new[] { "Clock", "TODO" },
            new[] { "todo", "clock" });

        Assert.Equal(new[] { "TODO", "Clock" }, sorted);
    }

    [Fact]
    public void Sort_IgnoresStaleOrderEntries()
    {
        // order 里留着已卸载的插件 id：不该让它占位，也不该抛。
        var sorted = PluginOrderResolver.Sort(
            new[] { "clock" },
            new[] { "removed", "clock" });

        Assert.Equal(new[] { "clock" }, sorted);
    }

    [Fact]
    public void Sort_HandlesNullOrderAndEmptyInput()
    {
        Assert.Empty(PluginOrderResolver.Sort(Array.Empty<string>(), null));

        // 没有 order → 全部算「不在 order 里」→ 按 id 字典序兜底。
        Assert.Equal(new[] { "a", "b" }, PluginOrderResolver.Sort(new[] { "b", "a" }, null));
    }

    [Fact]
    public void Sort_SkipsBlankIds()
    {
        var sorted = PluginOrderResolver.Sort(new[] { "clock", "", "  " }, new[] { "clock" });

        Assert.Equal(new[] { "clock" }, sorted);
    }

    [Fact]
    public void EnabledInUiOrder_FiltersDisabledButKeepsOrder()
    {
        var enabled = PluginOrderResolver.EnabledInUiOrder(
            new[] { "clock", "todo", "sysmon" },
            new[] { "todo", "clock", "sysmon" },
            new[] { "clock" });

        Assert.Equal(new[] { "todo", "sysmon" }, enabled);
    }

    [Fact]
    public void EnabledInUiOrder_DisabledMatchIsCaseInsensitive()
    {
        var enabled = PluginOrderResolver.EnabledInUiOrder(
            new[] { "Clock", "todo" },
            new[] { "todo", "clock" },
            new[] { "CLOCK" });

        Assert.Equal(new[] { "todo" }, enabled);
    }

    [Fact]
    public void EnabledInUiOrder_NullDisabledMeansAllEnabled()
    {
        var enabled = PluginOrderResolver.EnabledInUiOrder(
            new[] { "b", "a" },
            new[] { "a", "b" },
            null);

        Assert.Equal(new[] { "a", "b" }, enabled);
    }

    /// <summary>
    /// 两条路径（设置窗口列表 / 场景快照）必须给出同一个顺序 ——
    /// 这正是下沉前两份实现可能走偏的地方。
    /// </summary>
    [Fact]
    public void Sort_And_EnabledInUiOrder_AgreeOnRelativeOrder()
    {
        var installed = new[] { "clock", "todo", "sysmon", "weather" };
        var order = new[] { "weather", "todo" };
        var disabled = new[] { "todo" };

        var all = PluginOrderResolver.Sort(installed, order);
        var enabled = PluginOrderResolver.EnabledInUiOrder(installed, order, disabled);

        Assert.Equal(all.Where(id => id != "todo"), enabled);
    }
}
