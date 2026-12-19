using ScreenMate.Plugins;

namespace ScreenMate.Tests;

/// <summary>
/// 设置页「密钥」区显示状态（2026-12-19 重做）：只列已配置 ∪ 本次添加，其余收在下拉框里。
/// </summary>
public class PluginSecretPanelStateTests
{
    private static PluginSecret Secret(string key, string label)
        => new(key, label, Array.Empty<PluginConsoleLink>(), null, new[] { "api.example.com" });

    private static IReadOnlyList<PluginSecret> ThreeSecrets() => new[]
    {
        Secret("aKey", "A Key"),
        Secret("bKey", "B Key"),
        Secret("cKey", "C Key"),
    };

    [Fact]
    public void MultiSecret_ShowsOnlyConfigured_AndKeepsManifestOrder()
    {
        var state = new PluginSecretPanelState(ThreeSecrets(), new[] { "cKey", "aKey" });

        Assert.Equal(new[] { "aKey", "cKey" }, state.Visible.Select(s => s.Key));
        Assert.Equal(new[] { "bKey" }, state.Available.Select(s => s.Key));
        Assert.True(state.ShowPicker);
    }

    [Fact]
    public void MultiSecret_NothingConfigured_EmptyButPickerAvailable()
    {
        var state = new PluginSecretPanelState(ThreeSecrets());

        Assert.Empty(state.Visible);
        Assert.Equal(new[] { "aKey", "bKey", "cKey" }, state.Available.Select(s => s.Key));
        Assert.True(state.ShowPicker);
    }

    [Fact]
    public void MultiSecret_AllConfigured_PickerHidden()
    {
        var state = new PluginSecretPanelState(ThreeSecrets(), new[] { "aKey", "bKey", "cKey" });

        Assert.Equal(3, state.Visible.Count);
        Assert.Empty(state.Available);
        Assert.False(state.ShowPicker);
    }

    [Fact]
    public void Add_ShowsBar_AndRemovesFromAvailable()
    {
        var state = new PluginSecretPanelState(ThreeSecrets());

        Assert.True(state.Add("bKey"));

        Assert.Equal(new[] { "bKey" }, state.Visible.Select(s => s.Key));
        Assert.Equal(new[] { "aKey", "cKey" }, state.Available.Select(s => s.Key));
        Assert.True(state.IsVisible("bKey"));
        Assert.False(state.IsConfigured("bKey"));
    }

    [Fact]
    public void Add_IsCaseInsensitive_AndIgnoresUnknownOrDuplicate()
    {
        var state = new PluginSecretPanelState(ThreeSecrets());

        Assert.False(state.Add("nopeKey"));
        Assert.True(state.Add("BKEY"));
        Assert.False(state.Add("bKey"));
        Assert.Equal(new[] { "bKey" }, state.Visible.Select(s => s.Key));
    }

    [Fact]
    public void Dismiss_UnconfiguredTempRow_ReturnsToPicker()
    {
        var state = new PluginSecretPanelState(ThreeSecrets());
        state.Add("bKey");

        Assert.True(state.Dismiss("bKey"));

        Assert.Empty(state.Visible);
        Assert.Equal(new[] { "aKey", "bKey", "cKey" }, state.Available.Select(s => s.Key));
    }

    [Fact]
    public void Dismiss_ConfiguredKey_StaysVisible()
    {
        var state = new PluginSecretPanelState(ThreeSecrets(), new[] { "aKey" });

        state.Dismiss("aKey");

        Assert.Equal(new[] { "aKey" }, state.Visible.Select(s => s.Key));
    }

    [Fact]
    public void SetConfigured_ClearedKey_DisappearsAfterDismiss()
    {
        var state = new PluginSecretPanelState(ThreeSecrets(), new[] { "aKey" });

        // 清除成功：存储刷新为没配 + 清掉本次添加记录 → 横条收起、回到下拉框。
        state.SetConfigured(Array.Empty<string>());
        state.Dismiss("aKey");

        Assert.Empty(state.Visible);
        Assert.Contains(state.Available, s => s.Key == "aKey");
    }

    [Fact]
    public void SetConfigured_SavedKey_StaysVisibleAndBecomesConfigured()
    {
        var state = new PluginSecretPanelState(ThreeSecrets());
        state.Add("bKey");

        state.SetConfigured(new[] { "bKey" });

        Assert.True(state.IsConfigured("bKey"));
        Assert.Equal(new[] { "bKey" }, state.Visible.Select(s => s.Key));
        Assert.DoesNotContain(state.Available, s => s.Key == "bKey");
    }

    [Fact]
    public void SingleSecret_AlwaysVisible_NoPicker()
    {
        var secrets = new[] { Secret("onlyKey", "Only Key") };
        var state = new PluginSecretPanelState(secrets);

        Assert.True(state.AlwaysShowAll);
        Assert.Equal(new[] { "onlyKey" }, state.Visible.Select(s => s.Key));
        Assert.Empty(state.Available);
        Assert.False(state.ShowPicker);
        Assert.True(state.IsVisible("onlyKey"));

        // 清除后仍显示（改成「未配置」状态），不会凭空消失。
        state.SetConfigured(Array.Empty<string>());
        state.Dismiss("onlyKey");
        Assert.Equal(new[] { "onlyKey" }, state.Visible.Select(s => s.Key));
    }

    [Fact]
    public void NoSecrets_NoPickerNoVisible()
    {
        var state = new PluginSecretPanelState(Array.Empty<PluginSecret>());

        Assert.Empty(state.Visible);
        Assert.Empty(state.Available);
        Assert.False(state.ShowPicker);
        Assert.False(state.IsVisible("anyKey"));
    }
}
