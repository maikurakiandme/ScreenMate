using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ScreenMate.Core.Bridge;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Net;

namespace ScreenMate.Tests;

public class NetProxyTests
{
    [Theory]
    [InlineData("https://api.open-meteo.com/v1/forecast?latitude=1")]
    [InlineData("http://example.com/data.json")]
    public void IsAllowedUrl_AcceptsPublicHttpUrls(string url)
    {
        Assert.True(NetProxy.IsAllowedUrl(url, allowPrivateHosts: false, out var reason), reason);
    }

    [Theory]
    [InlineData("file:///C:/Windows/System32/drivers/etc/hosts")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://example.com/x")]
    [InlineData("not-a-url")]
    [InlineData("")]
    public void IsAllowedUrl_RejectsNonHttpSchemes(string url)
    {
        Assert.False(NetProxy.IsAllowedUrl(url, allowPrivateHosts: false, out _));
    }

    [Fact]
    public void IsAllowedUrl_RejectsCredentialsInUrl()
    {
        Assert.False(NetProxy.IsAllowedUrl("https://user:pass@example.com/x", allowPrivateHosts: false, out var reason));
        Assert.Contains("账号密码", reason);
    }

    [Theory]
    [InlineData("http://localhost/x")]
    [InlineData("http://127.0.0.1/x")]
    [InlineData("http://10.1.2.3/x")]
    [InlineData("http://172.16.0.1/x")]
    [InlineData("http://192.168.0.10/x")]
    [InlineData("http://169.254.1.1/x")]
    [InlineData("http://[::1]/x")]
    [InlineData("http://printer.local/x")]
    public void IsAllowedUrl_RejectsPrivateHosts(string url)
    {
        Assert.False(NetProxy.IsAllowedUrl(url, allowPrivateHosts: false, out var reason), reason);
        Assert.Contains("内网", reason);
    }

    [Fact]
    public void IsAllowedUrl_AllowsPrivateHostsWhenExplicitlyEnabled()
    {
        Assert.True(NetProxy.IsAllowedUrl("http://127.0.0.1:8080/x", allowPrivateHosts: true, out var reason), reason);
    }

    [Fact]
    public async Task FetchAsync_BlockedUrl_ReturnsErrorInsteadOfThrowing()
    {
        var proxy = new NetProxy(new HttpClient());

        var response = await proxy.FetchAsync(new NetFetchRequest("http://192.168.1.1/x"));

        Assert.False(response.Ok);
        Assert.Contains("内网", response.Error);
    }

    [Fact]
    public async Task FetchAsync_ReturnsBodyFromServer()
    {
        var port = GetFreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        var serving = Task.Run(async () =>
        {
            var context = await listener.GetContextAsync();
            var bytes = Encoding.UTF8.GetBytes("{\"temperature\":21.5}");
            context.Response.ContentType = "application/json";
            await context.Response.OutputStream.WriteAsync(bytes);
            context.Response.Close();
        });

        try
        {
            var proxy = new NetProxy(new HttpClient(), allowPrivateHosts: true);
            var response = await proxy.FetchAsync(new NetFetchRequest($"http://127.0.0.1:{port}/weather"));

            Assert.True(response.Ok, response.Error);
            Assert.Equal(200, response.Status);
            Assert.Equal("{\"temperature\":21.5}", response.Body);
            Assert.Contains("application/json", response.ContentType);

            using var doc = JsonDocument.Parse(response.Body);
            Assert.Equal(21.5, doc.RootElement.GetProperty("temperature").GetDouble());
        }
        finally
        {
            await serving;
            listener.Stop();
        }
    }

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}

public class BridgeDispatcherTests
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
    public async Task AsyncMethod_RespondsWithPayload()
    {
        var dispatcher = new BridgeDispatcher(new SilentLog());
        dispatcher.RegisterAsync("net.fetch", _ => Task.FromResult<object?>(new { ok = true, status = 200 }));

        string? response = null;
        await dispatcher.HandleAsync(
            """{ "type": "bridge.call", "id": "1", "payload": { "method": "net.fetch", "params": {} } }""",
            json => response = json);

        Assert.NotNull(response);
        using var doc = JsonDocument.Parse(response!);
        Assert.Equal(200, doc.RootElement.GetProperty("payload").GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task PermissionRequired_RejectsPluginWithoutPermission()
    {
        var dispatcher = new BridgeDispatcher(new SilentLog());
        dispatcher.PermissionResolver = _ => Array.Empty<string>();
        dispatcher.RegisterAsync("net.fetch", _ => Task.FromResult<object?>(new { ok = true }), "net");

        string? response = null;
        await dispatcher.HandleAsync(
            """
            { "type": "bridge.call", "id": "2", "payload": { "method": "net.fetch", "params": { "pluginId": "weather" } } }
            """,
            json => response = json);

        Assert.NotNull(response);
        using var doc = JsonDocument.Parse(response!);
        Assert.Contains("缺少权限", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task PermissionRequired_AllowsPluginWithPermission()
    {
        var dispatcher = new BridgeDispatcher(new SilentLog());
        dispatcher.PermissionResolver = _ => new[] { "net" };
        dispatcher.RegisterAsync("net.fetch", _ => Task.FromResult<object?>(new { ok = true }), "net");

        string? response = null;
        await dispatcher.HandleAsync(
            """
            { "type": "bridge.call", "id": "3", "payload": { "method": "net.fetch", "params": { "pluginId": "weather" } } }
            """,
            json => response = json);

        Assert.NotNull(response);
        using var doc = JsonDocument.Parse(response!);
        Assert.True(doc.RootElement.GetProperty("payload").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task UnknownMethod_ReturnsError()
    {
        var dispatcher = new BridgeDispatcher(new SilentLog());

        string? response = null;
        await dispatcher.HandleAsync(
            """{ "type": "bridge.call", "id": "4", "payload": { "method": "nope", "params": {} } }""",
            json => response = json);

        Assert.NotNull(response);
        using var doc = JsonDocument.Parse(response!);
        Assert.Contains("宿主未实现方法", doc.RootElement.GetProperty("error").GetString());
    }
}

public class BridgeBatchTests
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
    public async Task Batch_ReturnsAllResults()
    {
        var dispatcher = new BridgeDispatcher(new SilentLog());
        dispatcher.Register("time.now", _ => "now");

        string? response = null;
        await dispatcher.HandleAsync(
            """
            { "type": "bridge.batch", "calls": [
              { "id": "a", "method": "time.now", "params": {} },
              { "id": "b", "method": "nope", "params": {} }
            ] }
            """,
            json => response = json);

        Assert.NotNull(response);
        using var doc = JsonDocument.Parse(response!);
        Assert.Equal("bridge.results", doc.RootElement.GetProperty("type").GetString());
        var results = doc.RootElement.GetProperty("results");
        Assert.Equal(2, results.GetArrayLength());
        Assert.Equal("now", results[0].GetProperty("payload").GetString());
        Assert.Contains("宿主未实现方法", results[1].GetProperty("error").GetString());
    }

    [Fact]
    public async Task Batch_DedupesIdenticalCallsIgnoringPluginId()
    {
        var dispatcher = new BridgeDispatcher(new SilentLog());
        var calls = 0;
        dispatcher.Register("system.stats", _ =>
        {
            calls++;
            return new { cpu = 42 };
        }, "system-stats");
        dispatcher.PermissionResolver = _ => new[] { "system-stats" };

        string? response = null;
        await dispatcher.HandleAsync(
            """
            { "type": "bridge.batch", "calls": [
              { "id": "a", "method": "system.stats", "params": { "pluginId": "sysmon" } },
              { "id": "b", "method": "system.stats", "params": { "pluginId": "other" } }
            ] }
            """,
            json => response = json);

        Assert.NotNull(response);
        Assert.Equal(1, calls);
        using var doc = JsonDocument.Parse(response!);
        var results = doc.RootElement.GetProperty("results");
        Assert.Equal(42, results[0].GetProperty("payload").GetProperty("cpu").GetInt32());
        Assert.Equal(42, results[1].GetProperty("payload").GetProperty("cpu").GetInt32());
    }

    [Fact]
    public async Task Batch_StillChecksPermissionPerCall()
    {
        var dispatcher = new BridgeDispatcher(new SilentLog());
        dispatcher.Register("system.stats", _ => new { cpu = 1 }, "system-stats");
        dispatcher.PermissionResolver = pluginId => pluginId == "sysmon"
            ? new[] { "system-stats" }
            : Array.Empty<string>();

        string? response = null;
        await dispatcher.HandleAsync(
            """
            { "type": "bridge.batch", "calls": [
              { "id": "a", "method": "system.stats", "params": { "pluginId": "sysmon" } },
              { "id": "b", "method": "system.stats", "params": { "pluginId": "evil" } }
            ] }
            """,
            json => response = json);

        using var doc = JsonDocument.Parse(response!);
        var results = doc.RootElement.GetProperty("results");
        Assert.Equal(1, results[0].GetProperty("payload").GetProperty("cpu").GetInt32());
        Assert.Contains("缺少权限", results[1].GetProperty("error").GetString());
    }
}
