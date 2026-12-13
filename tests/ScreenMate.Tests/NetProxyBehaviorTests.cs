using System.Net;
using System.Net.Http;
using System.Text;
using ScreenMate.Core.Net;

namespace ScreenMate.Tests;

/// <summary>
/// NetProxy 的分支覆盖（docs/research/09 补测优先级 #1：SSRF 边界是安全防线）：
/// 超时钳制、303 转 GET、重定向链、无 Location 的 3xx、响应上限、字符集、
/// 异常兜底、请求头/请求体透传、URL 判定的边角。
/// </summary>
public class NetProxyBehaviorTests
{
    /// <summary>记录请求后转给可编排的响应函数；不发真网络请求。</summary>
    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public RecordingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        public List<(string Method, Uri? Uri, string? Body, string? CustomHeader)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((
                request.Method.Method,
                request.RequestUri,
                request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken),
                request.Headers.TryGetValues("X-Test", out var values) ? string.Join(",", values) : null));
            return await _responder(request, cancellationToken);
        }
    }

    private static HttpResponseMessage Ok(string body)
        => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Redirect(string location)
        => new(HttpStatusCode.Found) { Headers = { Location = new Uri(location) } };

    [Fact]
    public void IsAllowedUrl_RejectsNullAndWhitespace()
    {
        Assert.False(NetProxy.IsAllowedUrl(null, allowPrivateHosts: false, out _));
        Assert.False(NetProxy.IsAllowedUrl("   ", allowPrivateHosts: false, out var reason));
        Assert.Contains("为空", reason);
    }

    [Fact]
    public void IsAllowedUrl_TrimsSurroundingWhitespace()
    {
        Assert.True(NetProxy.IsAllowedUrl("  https://example.com/x  ", allowPrivateHosts: false, out var reason), reason);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("svc.internal")]
    [InlineData("[::1]")]
    [InlineData("example.local")]
    public void IsPrivateHost_RejectsLoopbackAndInternalNames(string host)
    {
        Assert.True(NetProxy.IsPrivateHost(host), host);
    }

    [Fact]
    public void IsPrivateHost_AllowsPublicName()
    {
        Assert.False(NetProxy.IsPrivateHost("example.com"));
    }

    [Theory]
    [InlineData("ff02::1")]
    [InlineData("::")]
    [InlineData("192.0.0.1")]
    public void IsPrivateAddress_RejectsMulticastUnspecifiedAndReserved(string ip)
    {
        Assert.True(NetProxy.IsPrivateAddress(IPAddress.Parse(ip)), ip);
    }

    [Fact]
    public async Task FetchAsync_TimeoutIsClampedToLowerBound()
    {
        var handler = new RecordingHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK); // 不可达
        });
        var proxy = new NetProxy(new HttpClient(handler));

        // TimeoutMs=5 低于下限 → 钳到 1000ms，错误信息里带的就是钳制后的值。
        var response = await proxy.FetchAsync(new NetFetchRequest("http://example.com/slow", TimeoutMs: 5));

        Assert.False(response.Ok);
        Assert.Contains("请求超时（1000ms）", response.Error);
    }

    [Fact]
    public async Task FetchAsync_UserCancellationPropagatesInsteadOfBeingSwallowed()
    {
        var handler = new RecordingHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK); // 不可达
        });
        var proxy = new NetProxy(new HttpClient(handler));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // 语义：调用方主动取消按惯例向上抛；只有超时才转成 Failed（不抛）。
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => proxy.FetchAsync(new NetFetchRequest("http://example.com/slow"), cts.Token));
    }

    [Fact]
    public async Task FetchAsync_SeeOther303_ConvertsPostToGetAndDropsBody()
    {
        var handler = new RecordingHandler((request, _) => Task.FromResult(
            request.Method == HttpMethod.Post
                ? Redirect("http://example.com/final")
                    .WithStatus(HttpStatusCode.SeeOther)
                : Ok("{\"ok\":true}")));
        var proxy = new NetProxy(new HttpClient(handler));

        var response = await proxy.FetchAsync(new NetFetchRequest("http://example.com/start", "POST", Body: "payload=1"));

        Assert.True(response.Ok, response.Error);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("POST", handler.Requests[0].Method);
        Assert.Equal("payload=1", handler.Requests[0].Body);
        Assert.Equal("GET", handler.Requests[1].Method);
        Assert.Null(handler.Requests[1].Body);
    }

    [Fact]
    public async Task FetchAsync_FollowsRedirectChainUpToLimit()
    {
        var handler = new RecordingHandler((request, _) =>
        {
            var hop = request.RequestUri!.AbsolutePath[^1] - '0';
            return Task.FromResult(hop < 4
                ? Redirect($"http://example.com/hop{hop + 1}")
                : Ok("{\"ok\":true}"));
        });
        var proxy = new NetProxy(new HttpClient(handler));

        var response = await proxy.FetchAsync(new NetFetchRequest("http://example.com/hop1"));

        // MaxRedirects=3 全用上仍能成功：hop1 → hop2 → hop3 →（3 跳）→ hop4 = OK，共 4 个请求。
        Assert.True(response.Ok, response.Error);
        Assert.Equal(4, handler.Requests.Count);
    }

    [Fact]
    public async Task FetchAsync_ResolvesRelativeRedirectLocation()
    {
        var handler = new RecordingHandler((request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath == "/base/start"
                ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("final", UriKind.Relative) } }
                : Ok("{\"ok\":true}")));
        var proxy = new NetProxy(new HttpClient(handler));

        var response = await proxy.FetchAsync(new NetFetchRequest("http://example.com/base/start"));

        Assert.True(response.Ok, response.Error);
        Assert.Equal("/base/final", handler.Requests[1].Uri!.AbsolutePath);
    }

    [Fact]
    public async Task FetchAsync_RedirectWithoutLocation_ReturnsResponseAsIs()
    {
        var handler = new RecordingHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)));
        var proxy = new NetProxy(new HttpClient(handler));

        var response = await proxy.FetchAsync(new NetFetchRequest("http://example.com/start"));

        // 没有 Location 的 3xx 不跟随，按原响应返回（Ok=false、状态码保留）。
        Assert.False(response.Ok);
        Assert.Equal(302, response.Status);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task FetchAsync_RejectsRedirectTargetWithCredentials()
    {
        var handler = new RecordingHandler((_, _) => Task.FromResult(Redirect("http://user:pass@example.com/x")));
        var proxy = new NetProxy(new HttpClient(handler));

        var response = await proxy.FetchAsync(new NetFetchRequest("http://example.com/start"));

        Assert.False(response.Ok);
        Assert.Contains("重定向目标被拒绝", response.Error);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task FetchAsync_RejectsOversizedResponse()
    {
        var handler = new RecordingHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(new byte[NetProxy.MaxResponseBytes + 1024]),
        }));
        var proxy = new NetProxy(new HttpClient(handler));

        var response = await proxy.FetchAsync(new NetFetchRequest("http://example.com/big"));

        Assert.False(response.Ok);
        Assert.Contains("响应超过上限", response.Error);
    }

    [Fact]
    public async Task FetchAsync_DecodesNonUtf8Charset()
    {
        const string body = "温度 21.5℃";
        var handler = new RecordingHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.Unicode), // charset=utf-16
        }));
        var proxy = new NetProxy(new HttpClient(handler));

        var response = await proxy.FetchAsync(new NetFetchRequest("http://example.com/utf16"));

        Assert.True(response.Ok, response.Error);
        Assert.Equal(body, response.Body);
    }

    [Fact]
    public async Task FetchAsync_FallsBackToUtf8OnUnknownCharset()
    {
        const string body = "{\"温度\":21.5}";
        var handler = new RecordingHandler((_, _) =>
        {
            var content = new StringContent(body, Encoding.UTF8);
            content.Headers.ContentType!.CharSet = "x-bogus-charset";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });
        var proxy = new NetProxy(new HttpClient(handler));

        var response = await proxy.FetchAsync(new NetFetchRequest("http://example.com/unknown-charset"));

        Assert.True(response.Ok, response.Error);
        Assert.Equal(body, response.Body);
    }

    [Fact]
    public async Task FetchAsync_HandlerFailure_ReturnsErrorInsteadOfThrowing()
    {
        var handler = new RecordingHandler((_, _) => throw new HttpRequestException("连接被重置。"));
        var proxy = new NetProxy(new HttpClient(handler));

        var response = await proxy.FetchAsync(new NetFetchRequest("http://example.com/x"));

        Assert.False(response.Ok);
        Assert.Contains("连接被重置", response.Error);
    }

    [Fact]
    public async Task FetchAsync_NonSuccessStatus_ReturnsBodyAndStatus()
    {
        var handler = new RecordingHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent("{\"error\":\"missing\"}", Encoding.UTF8, "application/json"),
        }));
        var proxy = new NetProxy(new HttpClient(handler));

        var response = await proxy.FetchAsync(new NetFetchRequest("http://example.com/missing"));

        Assert.False(response.Ok);
        Assert.Equal(404, response.Status);
        Assert.Equal("{\"error\":\"missing\"}", response.Body);
    }

    [Fact]
    public async Task FetchAsync_ForwardsHeadersAndBody()
    {
        var handler = new RecordingHandler((_, _) => Task.FromResult(Ok("{\"ok\":true}")));
        var proxy = new NetProxy(new HttpClient(handler));

        var response = await proxy.FetchAsync(new NetFetchRequest(
            "http://example.com/x",
            "POST",
            Headers: new Dictionary<string, string> { ["X-Test"] = "abc" },
            Body: "payload=1"));

        Assert.True(response.Ok, response.Error);
        var (method, _, body, customHeader) = Assert.Single(handler.Requests);
        Assert.Equal("POST", method);
        Assert.Equal("payload=1", body);
        Assert.Equal("abc", customHeader);
    }
}

internal static class HttpResponseMessageTestExtensions
{
    /// <summary>改状态码（构造 303 这类响应用）。</summary>
    public static HttpResponseMessage WithStatus(this HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode = status;
        return response;
    }
}
