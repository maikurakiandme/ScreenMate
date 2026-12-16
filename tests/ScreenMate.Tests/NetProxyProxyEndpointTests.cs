using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using ScreenMate.Core.Net;

namespace ScreenMate.Tests;

/// <summary>
/// 代理跳板端点识别（<see cref="ProxyEndpoints" />）与「走本地代理也能联网」的回归测试。
///
/// <para>真机事故（2026-12-16）：系统代理指向本机 127.0.0.1:7897 时，加固客户端的
/// ConnectCallback 收到的连接目标是**代理端点**，被内网判定整体拒绝 → 插件全部
/// 「无法连接到 127.0.0.1:7897」。内网拦截只针对请求目标，代理跳板必须放行。</para>
/// </summary>
public class NetProxyProxyEndpointTests
{
    /// <summary>可编排的假代理解析器。</summary>
    private sealed class StubProxy : IWebProxy
    {
        private readonly Func<Uri, Uri?> _resolve;
        private readonly Func<Uri, bool> _bypass;

        public StubProxy(Func<Uri, Uri?> resolve, Func<Uri, bool>? bypass = null)
        {
            _resolve = resolve;
            _bypass = bypass ?? (_ => false);
        }

        public ICredentials? Credentials { get; set; }

        public Uri? GetProxy(Uri destination) => _resolve(destination);

        public bool IsBypassed(Uri host) => _bypass(host);
    }

    [Fact]
    public void Resolve_NullProxy_ReturnsEmpty()
    {
        Assert.Empty(ProxyEndpoints.Resolve(null));
    }

    [Fact]
    public void Resolve_LocalProxy_FindsEndpointForBothSchemes()
    {
        var proxy = new StubProxy(_ => new Uri("http://127.0.0.1:7897"));

        var endpoints = ProxyEndpoints.Resolve(proxy);

        Assert.Single(endpoints);
        Assert.Equal(new ProxyEndpoint("127.0.0.1", 7897), endpoints[0]);
    }

    [Fact]
    public void Resolve_BypassedOrDirect_IsEmpty()
    {
        var bypassed = new StubProxy(uri => uri, _ => true);
        var direct = new StubProxy(uri => uri); // GetProxy 返回原地址 = 直连

        Assert.Empty(ProxyEndpoints.Resolve(bypassed));
        Assert.Empty(ProxyEndpoints.Resolve(direct));
    }

    [Fact]
    public void Resolve_PacThrows_FallsBackToStrict()
    {
        var broken = new StubProxy(_ => throw new InvalidOperationException("PAC 挂了"));

        Assert.Empty(ProxyEndpoints.Resolve(broken));
    }

    [Theory]
    [InlineData("127.0.0.1", 7897, true)]
    [InlineData("localhost", 7897, true)]
    [InlineData("[::1]", 7897, true)]
    [InlineData("127.0.0.1", 7898, false)]
    [InlineData("192.168.1.5", 7897, false)]
    public void IsConfiguredProxy_MatchesEndpoint(string host, int port, bool expected)
    {
        var proxy = new StubProxy(_ => new Uri("http://127.0.0.1:7897"));

        Assert.Equal(expected, ProxyEndpoints.IsConfiguredProxy(proxy, host, port));
    }

    /// <summary>
    /// 行为回归：请求经**本机代理**（127.0.0.1）必须能连出去——
    /// 修复前 ConnectCallback 把代理端点当内网目标拒绝，这里会失败。
    /// 用本地 TcpListener 假装代理，不发真实网络请求。
    /// </summary>
    [Fact]
    public async Task FetchAsync_ThroughLoopbackProxy_ConnectsToProxyEndpoint()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var acceptTask = Task.Run(async () =>
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var client = await listener.AcceptTcpClientAsync(timeout.Token);
            await using var stream = client.GetStream();
            var buffer = new byte[4096];
            _ = await stream.ReadAsync(buffer);
            var response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nhi");
            await stream.WriteAsync(response);
        });

        var proxy = new WebProxy($"http://127.0.0.1:{port}");
        var netProxy = new NetProxy(NetProxy.CreateHardenedClient(allowPrivateHosts: false, proxy: proxy));

        var result = await netProxy.FetchAsync(new NetFetchRequest("http://example.com/"));

        // 先断言结果（失败时别挂在假代理的 Accept 上），再等假代理收尾。
        Assert.True(result.Ok, result.Error);
        Assert.Equal(200, result.Status);
        Assert.Equal("hi", result.Body);
        await acceptTask.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
