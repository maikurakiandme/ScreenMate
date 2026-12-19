using System.Text.Json;
using ScreenMate.Core.Bridge;
using ScreenMate.Core.Diagnostics;

namespace ScreenMate.Tests;

/// <summary>
/// R8 插件身份（docs/archive/11-plugin-market.md §6.2）：桥调用的 pluginId 由宿主按消息来源注入，
/// 插件自报的 pluginId 无效；宿主页面只能调白名单方法。
/// </summary>
public class BridgeCallerTests
{
    private sealed class SilentLog : IAppLog
    {
        public void Info(string message)
        {
        }

        public void Warn(string message)
        {
        }

        public void Error(string message, Exception? exception = null)
        {
        }
    }

    [Fact]
    public async Task PluginCaller_OverridesForgedPluginIdAndResolvesPermissionsFromRealId()
    {
        var dispatcher = new BridgeDispatcher(new SilentLog());
        string? seenPluginId = null;
        string? permissionId = null;
        dispatcher.PermissionResolver = id =>
        {
            permissionId = id;
            return new[] { "net" };
        };
        dispatcher.Register(
            "settings.get",
            parameters =>
            {
                seenPluginId = parameters.TryGetProperty("pluginId", out var el) ? el.GetString() : null;
                return new { ok = true };
            },
            "net");

        string? response = null;
        await dispatcher.HandleAsync(
            """{ "type": "bridge.call", "id": "1", "payload": { "method": "settings.get", "params": { "pluginId": "token-usage" } } }""",
            json => response = json,
            BridgeCaller.ForPlugin("weather"));

        Assert.NotNull(response);
        Assert.Equal("weather", seenPluginId);
        Assert.Equal("weather", permissionId);
        Assert.DoesNotContain("\"error\"", response);
    }

    [Fact]
    public async Task PluginCaller_CannotCallLayoutMethods()
    {
        var dispatcher = new BridgeDispatcher(new SilentLog());
        var layoutCalled = false;
        dispatcher.Register("layout.save", _ =>
        {
            layoutCalled = true;
            return true;
        });

        string? response = null;
        await dispatcher.HandleAsync(
            """{ "type": "bridge.call", "id": "2", "payload": { "method": "layout.save", "params": {} } }""",
            json => response = json,
            BridgeCaller.ForPlugin("clock"));

        Assert.False(layoutCalled);
        using var doc = JsonDocument.Parse(response!);
        Assert.Contains("插件不能调用", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task HostPageCaller_CannotCallPluginScopedMethods()
    {
        var dispatcher = new BridgeDispatcher(new SilentLog());
        var settingsCalled = false;
        dispatcher.Register("settings.get", _ =>
        {
            settingsCalled = true;
            return new { };
        });

        string? response = null;
        await dispatcher.HandleAsync(
            """{ "type": "bridge.call", "id": "3", "payload": { "method": "settings.get", "params": { "pluginId": "clock" } } }""",
            json => response = json,
            BridgeCaller.ForHostPage());

        Assert.False(settingsCalled);
        using var doc = JsonDocument.Parse(response!);
        Assert.Contains("方法不可用", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task HostPageCaller_AllowsLayoutAndLogMethods()
    {
        var dispatcher = new BridgeDispatcher(new SilentLog());
        dispatcher.Register("layout.reset", _ => true);
        dispatcher.Register("log", _ => true);

        string? resetResponse = null;
        await dispatcher.HandleAsync(
            """{ "type": "bridge.call", "id": "4", "payload": { "method": "layout.reset", "params": {} } }""",
            json => resetResponse = json,
            BridgeCaller.ForHostPage());

        string? logResponse = null;
        await dispatcher.HandleAsync(
            """{ "type": "bridge.call", "id": "5", "payload": { "method": "log", "params": { "message": "hi" } } }""",
            json => logResponse = json,
            BridgeCaller.ForHostPage());

        Assert.DoesNotContain("\"error\"", resetResponse);
        Assert.DoesNotContain("\"error\"", logResponse);
    }

    [Fact]
    public async Task PluginCaller_CannotCallPluginManagementMethods()
    {
        var dispatcher = new BridgeDispatcher(new SilentLog());
        var called = false;
        dispatcher.Register("plugins.listAvailable", _ =>
        {
            called = true;
            return Array.Empty<object>();
        });
        dispatcher.Register("plugins.setEnabled", _ =>
        {
            called = true;
            return new { ok = true };
        });

        string? listResponse = null;
        await dispatcher.HandleAsync(
            """{ "type": "bridge.call", "id": "6", "payload": { "method": "plugins.listAvailable", "params": {} } }""",
            json => listResponse = json,
            BridgeCaller.ForPlugin("clock"));

        string? toggleResponse = null;
        await dispatcher.HandleAsync(
            """{ "type": "bridge.call", "id": "7", "payload": { "method": "plugins.setEnabled", "params": { "pluginId": "weather", "enabled": false } } }""",
            json => toggleResponse = json,
            BridgeCaller.ForPlugin("clock"));

        Assert.False(called);
        using var listDoc = JsonDocument.Parse(listResponse!);
        using var toggleDoc = JsonDocument.Parse(toggleResponse!);
        Assert.Contains("插件不能调用", listDoc.RootElement.GetProperty("error").GetString());
        Assert.Contains("插件不能调用", toggleDoc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task HostPageCaller_AllowsPluginManagementMethods()
    {
        var dispatcher = new BridgeDispatcher(new SilentLog());
        dispatcher.Register("plugins.listAvailable", _ => new[] { new { id = "weather" } });
        dispatcher.Register("plugins.setEnabled", _ => new { ok = true, changed = true });

        string? listResponse = null;
        await dispatcher.HandleAsync(
            """{ "type": "bridge.call", "id": "8", "payload": { "method": "plugins.listAvailable", "params": {} } }""",
            json => listResponse = json,
            BridgeCaller.ForHostPage());

        string? toggleResponse = null;
        await dispatcher.HandleAsync(
            """{ "type": "bridge.call", "id": "9", "payload": { "method": "plugins.setEnabled", "params": { "pluginId": "weather", "enabled": true } } }""",
            json => toggleResponse = json,
            BridgeCaller.ForHostPage());

        Assert.DoesNotContain("\"error\"", listResponse);
        Assert.DoesNotContain("\"error\"", toggleResponse);
    }

    [Fact]
    public async Task BatchCall_AppliesAuthenticatedPluginIdPerCall()
    {
        var dispatcher = new BridgeDispatcher(new SilentLog());
        var seen = new List<string?>();
        dispatcher.Register("log", parameters =>
        {
            seen.Add(parameters.TryGetProperty("pluginId", out var el) ? el.GetString() : null);
            return true;
        });

        string? response = null;
        await dispatcher.HandleAsync(
            """
            { "type": "bridge.batch", "calls": [
              { "id": "a", "method": "log", "params": { "message": "1", "pluginId": "token-usage" } },
              { "id": "b", "method": "log", "params": { "message": "2" } }
            ] }
            """,
            json => response = json,
            BridgeCaller.ForPlugin("clock"));

        Assert.NotNull(response);
        using var doc = JsonDocument.Parse(response!);
        Assert.Equal(2, doc.RootElement.GetProperty("results").GetArrayLength());
        Assert.All(seen, id => Assert.Equal("clock", id));
    }
}
