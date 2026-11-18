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
/// </summary>
public sealed class NetProxy
{
    public const int MaxResponseBytes = 2 * 1024 * 1024;
    public const int DefaultTimeoutMs = 10000;
    public const int MaxTimeoutMs = 30000;

    private readonly HttpClient _client;
    private readonly bool _allowPrivateHosts;

    public NetProxy(HttpClient? client = null, bool allowPrivateHosts = false)
    {
        _allowPrivateHosts = allowPrivateHosts;
        _client = client ?? new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan, // 每次请求单独用 CancellationToken 控制超时
        };
    }

    /// <summary>URL 是否允许访问。</summary>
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

        if (IPAddress.IsLoopback(ip))
        {
            return true;
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254);
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = ip.GetAddressBytes();
            // fc00::/7（唯一本地地址）、fe80::/10（链路本地）
            if ((b[0] & 0xFE) == 0xFC || (b[0] == 0xFE && (b[1] & 0xC0) == 0x80))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>发起请求；失败以 Error 字段回传（不抛异常，便于插件降级显示）。</summary>
    public async Task<NetFetchResponse> FetchAsync(NetFetchRequest request, CancellationToken cancellationToken = default)
    {
        if (!IsAllowedUrl(request.Url, _allowPrivateHosts, out var reason))
        {
            return NetFetchResponse.Failed(reason);
        }

        var timeout = Math.Clamp(request.TimeoutMs, 1000, MaxTimeoutMs);
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        try
        {
            using var message = new HttpRequestMessage(new HttpMethod(request.Method.ToUpperInvariant()), request.Url.Trim());

            if (!string.IsNullOrEmpty(request.Body))
            {
                message.Content = new StringContent(request.Body, Encoding.UTF8);
            }

            if (request.Headers is not null)
            {
                foreach (var header in request.Headers)
                {
                    message.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            using var response = await _client.SendAsync(
                message,
                HttpCompletionOption.ResponseHeadersRead,
                timeoutSource.Token);

            var contentType = response.Content.Headers.ContentType?.ToString() ?? string.Empty;
            var body = await ReadBoundedAsync(response, timeoutSource.Token);

            return new NetFetchResponse(
                response.IsSuccessStatusCode,
                (int)response.StatusCode,
                contentType,
                body,
                null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return NetFetchResponse.Failed($"请求超时（{timeout}ms）。");
        }
        catch (HttpRequestException ex)
        {
            return NetFetchResponse.Failed(ex.Message);
        }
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

        var contentType = response.Content.Headers.ContentType?.CharSet;
        var encoding = string.IsNullOrWhiteSpace(contentType) ? Encoding.UTF8 : Encoding.GetEncoding(contentType);
        return encoding.GetString(buffer.ToArray());
    }
}
