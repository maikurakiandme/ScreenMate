using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;

namespace ScreenMate.Core.Net;

/// <summary>net.fetch 的请求参数（契约见 docs/design/04-plugin-ecosystem.md）。</summary>
public sealed record NetFetchRequest(
    string Url,
    string Method = "GET",
    IReadOnlyDictionary<string, string>? Headers = null,
    string? Body = null,
    int TimeoutMs = 10000);

/// <summary>net.fetch 的响应。</summary>
public sealed record NetFetchResponse(bool Ok, int Status, string ContentType, string Body, string? Error)
{
    public static NetFetchResponse Failed(string error) => new(false, 0, string.Empty, string.Empty, error);
}

/// <summary>
/// 受控网络代理：插件通过数据桥 net.fetch 走这里。
/// 安全边界（宿主强制）：仅 http/https、URL 不带凭据、默认拒绝内网地址、超时上限 30s、响应上限 2MB。
///
/// <para><b>重定向必须由本类自己跟随</b>（每跳重新校验），不能交给 HttpClient 自动跟随：
/// 自动跟随会让「公网域名 → 302 → 内网地址」绕过基于主机名的内网判定（见 docs/design/15）。</para>
/// </summary>
public sealed class NetProxy
{
    public const int MaxResponseBytes = 2 * 1024 * 1024;
    public const int DefaultTimeoutMs = 10000;
    public const int MaxTimeoutMs = 30000;

    /// <summary>最多跟随的重定向次数（每一跳都重新校验目标地址）。</summary>
    public const int MaxRedirects = 3;

    private readonly HttpClient _client;
    private readonly bool _allowPrivateHosts;

    /// <summary>是否由本类自己处理重定向（始终为 true：注入的客户端若自己跟随，本类看不到 3xx）。</summary>
    private readonly bool _manualRedirects = true;

    /// <param name="client">
    /// 注入自定义客户端（测试用）。<b>注入的客户端必须自己关闭自动重定向</b>
    /// （<c>new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })</c>），
    /// 否则重定向会绕过本类的逐跳校验。不注入时使用内置的加固客户端。
    /// </param>
    /// <param name="allowPrivateHosts">是否允许访问内网地址（仅内部开发用，默认禁止）。</param>
    public NetProxy(HttpClient? client = null, bool allowPrivateHosts = false)
    {
        _allowPrivateHosts = allowPrivateHosts;
        if (client is null)
        {
            _client = CreateHardenedClient(allowPrivateHosts);
        }
        else
        {
            _client = client;
        }
    }

    /// <summary>URL 是否允许访问（同步判定，只看 URL 本身；DNS 层面的判定在请求时做）。</summary>
    public static bool IsAllowedUrl(string? url, bool allowPrivateHosts, out string reason)
    {
        reason = string.Empty;

        if (string.IsNullOrWhiteSpace(url))
        {
            reason = "URL 为空。";
            return false;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            reason = "URL 不是绝对地址。";
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            reason = $"只允许 http/https，收到 {uri.Scheme}。";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            reason = "URL 不允许携带账号密码。";
            return false;
        }

        if (!allowPrivateHosts && IsPrivateHost(uri.Host))
        {
            reason = $"不允许访问内网地址：{uri.Host}。";
            return false;
        }

        return true;
    }

    /// <summary>是否内网/回环地址（防止插件借宿主扫内网）。</summary>
    public static bool IsPrivateHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return true;
        }

        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!IPAddress.TryParse(host.Trim('[', ']'), out var ip))
        {
            return false;
        }

        return IsPrivateAddress(ip);
    }

    /// <summary>
    /// 是否内网/回环/链路本地地址（IP 判定）。
    /// 域名解析到这些地址时同样要拦（否则 <c>http://localtest.me/</c> 这类域名能绕过主机名判定）。
    /// </summary>
    public static bool IsPrivateAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 0                                     // 0.0.0.0/8
                || b[0] == 10                                    // 10/8
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)    // 172.16/12
                || (b[0] == 192 && b[1] == 168)                  // 192.168/16
                || (b[0] == 169 && b[1] == 254)                  // 169.254/16 链路本地
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)    // 100.64/10 运营商级 NAT
                || (b[0] == 192 && b[1] == 0 && b[2] == 0)       // 192.0.0/24 协议保留
                || (b[0] == 198 && (b[1] == 18 || b[1] == 19))  // 198.18/15 基准测试
                || b[0] >= 224;                                 // 组播与保留
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv6LinkLocal || address.IsIPv6Multicast)
            {
                return true;
            }

            var b = address.GetAddressBytes();
            // fc00::/7（唯一本地地址）
            if ((b[0] & 0xFE) == 0xFC)
            {
                return true;
            }

            // ::1 / ::（未指定）
            if (address.Equals(IPAddress.IPv6Loopback) || address.Equals(IPAddress.IPv6Any))
            {
                return true;
            }

            // IPv4 映射地址（::ffff:127.0.0.1）按 IPv4 规则判
            if (address.IsIPv4MappedToIPv6)
            {
                return IsPrivateAddress(address.MapToIPv4());
            }
        }

        return false;
    }

    /// <summary>
    /// 发起请求；失败以 Error 字段回传（不抛异常，便于插件降级显示）。
    /// 重定向由本类手动跟随，每跳重新做内网判定。
    /// </summary>
    public async Task<NetFetchResponse> FetchAsync(NetFetchRequest request, CancellationToken cancellationToken = default)
    {
        if (!IsAllowedUrl(request.Url, _allowPrivateHosts, out var reason))
        {
            return NetFetchResponse.Failed(reason);
        }

        var timeout = Math.Clamp(request.TimeoutMs, 1000, MaxTimeoutMs);
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        var url = request.Url.Trim();
        var method = request.Method.ToUpperInvariant();

        try
        {
            for (var redirect = 0; ; redirect++)
            {
                using var message = new HttpRequestMessage(new HttpMethod(method), url);
                ApplyBody(message, request.Body);
                ApplyHeaders(message, request.Headers);

                using var response = await _client.SendAsync(
                    message,
                    HttpCompletionOption.ResponseHeadersRead,
                    timeoutSource.Token);

                // 重定向：自己跟随，每跳重新校验（自动跟随会让公网域名跳进内网）。
                if (_manualRedirects && IsRedirect(response.StatusCode) && response.Headers.Location is not null)
                {
                    if (redirect >= MaxRedirects)
                    {
                        return NetFetchResponse.Failed($"重定向次数超过上限（{MaxRedirects}）。");
                    }

                    var next = new Uri(new Uri(url), response.Headers.Location);
                    var nextUrl = next.ToString();

                    if (!IsAllowedUrl(nextUrl, _allowPrivateHosts, out var redirectReason))
                    {
                        return NetFetchResponse.Failed($"重定向目标被拒绝：{redirectReason}");
                    }

                    // 303 See Other 按浏览器语义转成 GET。
                    if (response.StatusCode == HttpStatusCode.SeeOther && method != "GET")
                    {
                        method = "GET";
                        request = request with { Body = null };
                    }

                    url = nextUrl;
                    continue;
                }

                var contentType = response.Content.Headers.ContentType?.ToString() ?? string.Empty;
                var body = await ReadBoundedAsync(response, timeoutSource.Token);

                return new NetFetchResponse(
                    response.IsSuccessStatusCode,
                    (int)response.StatusCode,
                    contentType,
                    body,
                    null);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return NetFetchResponse.Failed($"请求超时（{timeout}ms）。");
        }
        catch (HttpRequestException ex)
        {
            return NetFetchResponse.Failed(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            // 例如响应声明了未知字符集 → GetEncoding 抛错。
            return NetFetchResponse.Failed(ex.Message);
        }
    }

    private static bool IsRedirect(HttpStatusCode status)
        => status is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private static void ApplyBody(HttpRequestMessage message, string? body)
    {
        if (!string.IsNullOrEmpty(body))
        {
            message.Content = new StringContent(body, Encoding.UTF8);
        }
    }

    private static void ApplyHeaders(HttpRequestMessage message, IReadOnlyDictionary<string, string>? headers)
    {
        if (headers is null)
        {
            return;
        }

        foreach (var header in headers)
        {
            message.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
    }

    /// <summary>
    /// 可复用的加固 HttpClient（插件市场下载器共用同一套边界）：
    /// 关闭自动重定向（调用方自行逐跳校验）+ 连接层 DNS 内网校验。
    ///
    /// <para>注意：默认仍使用系统代理（企业网络里插件要能走代理才能联网）。
    /// 走代理时目标域名由代理服务器解析，本机的 IP 校验会失效——
    /// 此时内网边界只能靠「主机名判定 + 代理自身的策略」兜底。</para>
    ///
    /// <para><b>代理跳板端点不受内网拦截</b>（<see cref="ProxyEndpoints" />）：走代理时代理连接的目标是
    /// 代理本身（本机代理就是 127.0.0.1:端口），把它当内网目标拒绝会让所有走本地代理的机器上网全灭
    /// （2026-12-16 真机踩过）。内网拦截只针对请求目标；识别不出来的端点仍严格拒绝。</para>
    /// </summary>
    /// <param name="allowPrivateHosts">是否允许访问内网地址（仅内部开发用，默认禁止）。</param>
    /// <param name="proxy">自定义代理（测试用）；默认跟随系统代理。</param>
    public static HttpClient CreateHardenedClient(bool allowPrivateHosts, IWebProxy? proxy = null)
    {
        var effectiveProxy = proxy ?? HttpClient.DefaultProxy;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectCallback = async (context, cancellationToken) =>
            {
                var host = context.DnsEndPoint.Host;
                var port = context.DnsEndPoint.Port;

                // 走代理时代理连接的目标是代理端点（可能在本机回环上），
                // 不是「请求目标解析到内网」——放行代理跳板，其余照旧严格。
                var isProxyHop = ProxyEndpoints.IsConfiguredProxy(effectiveProxy, host, port);

                IPAddress[] addresses;
                try
                {
                    addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
                }
                catch (Exception ex) when (ex is System.Net.Sockets.SocketException or ArgumentException)
                {
                    throw new HttpRequestException($"域名解析失败：{host}");
                }

                Exception? lastError = null;
                foreach (var address in addresses)
                {
                    if (!isProxyHop && !allowPrivateHosts && IsPrivateAddress(address))
                    {
                        lastError = new HttpRequestException($"目标地址解析到内网，已拒绝：{host}（{address}）");
                        continue;
                    }

                    var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
                    {
                        NoDelay = true,
                    };

                    try
                    {
                        await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (Exception ex)
                    {
                        lastError = ex;
                        socket.Dispose();
                    }
                }

                throw new HttpRequestException(
                    isProxyHop
                        ? $"无法连接到代理 {host}:{port}（系统代理可能没在运行）。"
                        : $"无法连接到 {host}:{port}。",
                    lastError);
            },
        };

        if (proxy is not null)
        {
            handler.Proxy = proxy;
        }

        return new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan, // 每次请求单独用 CancellationToken 控制超时
        };
    }

    /// <summary>读响应体，超过上限直接失败（不让大响应吃内存）。</summary>
    private static async Task<string> ReadBoundedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        var total = 0;

        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read <= 0)
            {
                break;
            }

            total += read;
            if (total > MaxResponseBytes)
            {
                throw new HttpRequestException($"响应超过上限（{MaxResponseBytes / 1024 / 1024}MB）。");
            }

            buffer.Write(chunk, 0, read);
        }

        var charset = response.Content.Headers.ContentType?.CharSet;
        var encoding = string.IsNullOrWhiteSpace(charset) ? Encoding.UTF8 : SafeEncoding(charset);
        return encoding.GetString(buffer.ToArray());
    }

    private static Encoding SafeEncoding(string charset)
    {
        try
        {
            return Encoding.GetEncoding(charset);
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8;
        }
    }
}
