using System.Net;
using System.Net.Http;
using System.Text;
using ScreenMate.Core.Net;

namespace ScreenMate.Core.Tests;

/// <summary>
/// net.fetch 的安全边界测试（docs/design/15 §P0-1）：
/// 内网拦截、重定向逐跳校验、私网网段判定。
/// </summary>
public class NetProxySecurityTests
{
    /// <summary>可编排的假 HTTP 处理器：不发真网络请求。</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        public List<Uri> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(_responder(request));
        }
    }

    private static HttpResponseMessage Redirect(string location)
        => new(HttpStatusCode.Found) { Headers = { Location = new Uri(location) } };

    private static HttpResponseMessage Ok(string body)
        => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.254")]
    [InlineData("192.168.0.10")]
    [InlineData("169.254.1.1")]
    [InlineData("100.64.0.1")]
    [InlineData("198.18.0.1")]
    [InlineData("224.0.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fc00::1")]
    [InlineData("::ffff:127.0.0.1")]
    public void IsPrivateAddress_RejectsInternalRanges(string ip)
    {
        Assert.True(NetProxy.IsPrivateAddress(IPAddress.Parse(ip)), ip);
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("1.1.1.1")]
    [InlineData("172.32.0.1")]
    [InlineData("172.15.0.1")]
    [InlineData("100.63.0.1")]
    [InlineData("2001:4860:4860::8888")]
    public void IsPrivateAddress_AllowsPublicAddresses(string ip)
    {
        Assert.False(NetProxy.IsPrivateAddress(IPAddress.Parse(ip)), ip);
    }

    [Fact]
    public async Task FetchAsync_RejectsRedirectToPrivateAddress()
    {
        var handler = new StubHandler(_ => Redirect("http://192.168.1.1/admin"));
        var proxy = new NetProxy(new HttpClient(handler));

        var response = await proxy.FetchAsync(new NetFetchRequest("http://example.com/start"));

        Assert.False(response.Ok);
        Assert.Contains("重定向目标被拒绝", response.Error);

        // 只发了第一个请求（重定向目标根本没被访问）。
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task FetchAsync_RejectsRedirectToLoopback()
    {
        var handler = new StubHandler(_ => Redirect("http://127.0.0.1:8080/"));
        var proxy = new NetProxy(new HttpClient(handler));

        var response = await proxy.FetchAsync(new NetFetchRequest("http://example.com/start"));

        Assert.False(response.Ok);
        Assert.Contains("重定向目标被拒绝", response.Error);
    }

    [Fact]
    public async Task FetchAsync_FollowsRedirectToPublicAddress()
    {
        var handler = new StubHandler(request =>
            request.RequestUri!.Host == "example.com"
                ? Redirect("http://example.org/final")
                : Ok("{\"ok\":true}"));
        var proxy = new NetProxy(new HttpClient(handler));

        var response = await proxy.FetchAsync(new NetFetchRequest("http://example.com/start"));

        Assert.True(response.Ok, response.Error);
        Assert.Equal("{\"ok\":true}", response.Body);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("example.org", handler.Requests[1].Host);
    }

    [Fact]
    public async Task FetchAsync_StopsAfterTooManyRedirects()
    {
        var handler = new StubHandler(_ => Redirect("http://example.com/loop"));
        var proxy = new NetProxy(new HttpClient(handler));

        var response = await proxy.FetchAsync(new NetFetchRequest("http://example.com/start"));

        Assert.False(response.Ok);
        Assert.Contains("重定向次数超过上限", response.Error);
    }
}
