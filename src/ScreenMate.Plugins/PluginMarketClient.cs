using System.Net;
using System.Text;
using System.Text.Json;
using ScreenMate.Core.Net;

namespace ScreenMate.Plugins;

/// <summary>市场取数异常（网络失败 / HTTP 非 2xx / 包超限 / 校验不通过）。</summary>
public sealed class MarketFetchException(string message) : Exception(message);

/// <summary>取数响应（文本接口：索引与下架名单）。</summary>
/// <param name="NotModified">服务端回了 304（带 ETag 的条件请求命中）。</param>
/// <param name="Body">响应体；<paramref name="NotModified"/> 时为 null。</param>
/// <param name="ETag">响应里的 ETag（没有则 null）。</param>
public sealed record MarketFetchResponse(bool NotModified, string? Body, string? ETag);

/// <summary>
/// 市场取数抽象（生产实现是 <see cref="HttpMarketFetcher"/> / <see cref="DirectoryMarketFetcher"/>；
/// 测试注入假实现，不碰真网）。
/// </summary>
public interface IMarketFetcher
{
    /// <summary>取文本接口（可带 ETag 做条件请求）。失败抛 <see cref="MarketFetchException"/>。</summary>
    Task<MarketFetchResponse> FetchTextAsync(string url, string? etag, CancellationToken cancellationToken);

    /// <summary>下载文件到指定路径。失败 / 超限抛 <see cref="MarketFetchException"/>。</summary>
    Task DownloadToFileAsync(string url, string destinationPath, long maxBytes, CancellationToken cancellationToken);
}

/// <summary>
/// 生产取数：https、手动跟随重定向（≤3 跳，每跳重新校验）、禁凭据、禁内网地址
/// （<see cref="NetProxy.CreateHardenedClient"/> 的连接层 DNS 校验）、超时与体积上限。
/// </summary>
public sealed class HttpMarketFetcher : IMarketFetcher
{
    /// <summary>索引 / 下架名单的响应体上限（2MB）。</summary>
    public const int MaxTextBytes = 2 * 1024 * 1024;

    private static readonly TimeSpan TextTimeout = TimeSpan.FromSeconds(30);

    /// <summary>包下载的等待上限（64MB 慢网下 30 秒不够）。</summary>
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(180);

    private readonly HttpClient _client;
    private readonly bool _allowPrivateHosts;

    public HttpMarketFetcher(bool allowPrivateHosts = false)
    {
        _client = NetProxy.CreateHardenedClient(allowPrivateHosts);
        _allowPrivateHosts = allowPrivateHosts;
    }

    public async Task<MarketFetchResponse> FetchTextAsync(string url, string? etag, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TextTimeout);

        try
        {
            using var response = await SendAsync(url, etag, timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                return new MarketFetchResponse(NotModified: true, Body: null, ETag: etag);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new MarketFetchException($"HTTP {(int)response.StatusCode}");
            }

            var body = await ReadBoundedTextAsync(response, MaxTextBytes, timeout.Token);
            var newEtag = response.Headers.ETag?.Tag;
            return new MarketFetchResponse(NotModified: false, body, newEtag);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new MarketFetchException("请求超时（30 秒）。");
        }
        catch (HttpRequestException ex)
        {
            throw new MarketFetchException(ex.Message);
        }
    }

    public async Task DownloadToFileAsync(string url, string destinationPath, long maxBytes, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DownloadTimeout);

        try
        {
            using var response = await SendAsync(url, null, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw new MarketFetchException($"HTTP {(int)response.StatusCode}");
            }

            await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
            await using var output = File.Create(destinationPath);
            var chunk = new byte[81920];
            long total = 0;

            while (true)
            {
                var read = await input.ReadAsync(chunk, timeout.Token);
                if (read <= 0)
                {
                    break;
                }

                total += read;
                if (total > maxBytes)
                {
                    throw new MarketFetchException($"插件包超过体积上限（{maxBytes / 1024 / 1024}MB）。");
                }

                await output.WriteAsync(chunk.AsMemory(0, read), timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new MarketFetchException("下载超时。");
        }
        catch (HttpRequestException ex)
        {
            throw new MarketFetchException(ex.Message);
        }
    }

    /// <summary>发 GET 并手动跟随重定向（每跳校验 https + 地址边界）。</summary>
    private async Task<HttpResponseMessage> SendAsync(string url, string? etag, CancellationToken cancellationToken)
    {
        var current = url?.Trim() ?? string.Empty;

        for (var redirect = 0; ; redirect++)
        {
            ValidateUrl(current);

            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            if (!string.IsNullOrEmpty(etag))
            {
                request.Headers.TryAddWithoutValidation("If-None-Match", etag);
            }

            var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (!IsRedirect(response.StatusCode) || response.Headers.Location is null)
            {
                return response;
            }

            var next = new Uri(new Uri(current), response.Headers.Location).ToString();
            response.Dispose();

            if (redirect >= NetProxy.MaxRedirects)
            {
                throw new MarketFetchException($"重定向次数超过上限（{NetProxy.MaxRedirects}）。");
            }

            current = next;
        }
    }

    private void ValidateUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new MarketFetchException("市场地址只允许 https。");
        }

        if (!NetProxy.IsAllowedUrl(url, _allowPrivateHosts, out var reason))
        {
            throw new MarketFetchException(reason);
        }
    }

    private static bool IsRedirect(HttpStatusCode status)
        => status is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private static async Task<string> ReadBoundedTextAsync(
        HttpResponseMessage response,
        int maxBytes,
        CancellationToken cancellationToken)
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
            if (total > maxBytes)
            {
                throw new MarketFetchException($"响应超过上限（{maxBytes / 1024 / 1024}MB）。");
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}

/// <summary>
/// 本地目录取数（<c>--market-source &lt;目录&gt;</c> 的假索引 / 镜像 / 探针用）：
/// 索引与下架名单是目录里的文件；条目里的 <c>url</c> 只取文件名，从同一目录读包。
/// </summary>
public sealed class DirectoryMarketFetcher : IMarketFetcher
{
    private readonly string _root;

    public DirectoryMarketFetcher(string root)
    {
        _root = Path.GetFullPath(root);
    }

    public Task<MarketFetchResponse> FetchTextAsync(string url, string? etag, CancellationToken cancellationToken)
    {
        var file = ResolveFile(url);
        if (!File.Exists(file))
        {
            throw new MarketFetchException($"找不到文件：{file}");
        }

        var info = new FileInfo(file);
        if (info.Length > HttpMarketFetcher.MaxTextBytes)
        {
            throw new MarketFetchException("响应超过上限（2MB）。");
        }

        return Task.FromResult(new MarketFetchResponse(NotModified: false, File.ReadAllText(file), ETag: null));
    }

    public async Task DownloadToFileAsync(string url, string destinationPath, long maxBytes, CancellationToken cancellationToken)
    {
        var source = ResolveFile(url);
        if (!File.Exists(source))
        {
            throw new MarketFetchException($"找不到插件包：{source}");
        }

        var info = new FileInfo(source);
        if (info.Length > maxBytes)
        {
            throw new MarketFetchException($"插件包超过体积上限（{maxBytes / 1024 / 1024}MB）。");
        }

        await using var input = File.OpenRead(source);
        await using var output = File.Create(destinationPath);
        await input.CopyToAsync(output, cancellationToken);
    }

    /// <summary>
    /// url → 本地文件：本身是存在的本地路径就直接用；否则取 URL 路径的最后一段（文件名），
    /// 只允许落在 _root 下（拒绝路径穿越）。
    /// </summary>
    private string ResolveFile(string url)
    {
        if (File.Exists(url))
        {
            return Path.GetFullPath(url);
        }

        var name = url;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            name = Uri.UnescapeDataString(uri.AbsolutePath);
        }

        name = Path.GetFileName(name.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new MarketFetchException($"无法解析地址：{url}");
        }

        return Path.Combine(_root, name);
    }
}

/// <summary>市场索引的取数结果。<see cref="Index"/> 为 null 表示连缓存都没有（断网首装）。</summary>
public sealed record MarketIndexFetchResult(
    MarketIndexParseResult? Index,
    DateTimeOffset? FetchedAt,
    bool FromCache,
    string? Error);

/// <summary>下架名单的取数结果。<see cref="Blocklist"/> 取不到时是上次缓存或空名单。</summary>
public sealed record MarketBlocklistFetchResult(
    PluginBlocklist Blocklist,
    DateTimeOffset? FetchedAt,
    bool FromCache,
    string? Error);

/// <summary>插件包下载结果（成功给本地临时文件路径，失败给一行说明）。</summary>
public sealed record MarketDownloadResult(string? FilePath, string? Error);

/// <summary>
/// 市场客户端：拉 <c>index.json</c> / <c>blocklist.json</c>（ETag 缓存，断网用上次缓存），
/// 下载插件包（体积上限 + sha256 校验）。不发任何后台请求——只在调用时拉。
/// </summary>
public sealed class PluginMarketClient
{
    private const string IndexCacheName = "index.json";
    private const string BlocklistCacheName = "blocklist.json";

    private readonly string _indexUrl;
    private readonly string _blocklistUrl;
    private readonly string _cacheRoot;
    private readonly IMarketFetcher _fetcher;
    private readonly Action<string>? _log;

    public PluginMarketClient(
        string indexUrl,
        string blocklistUrl,
        string cacheRoot,
        IMarketFetcher fetcher,
        Action<string>? log = null)
    {
        _indexUrl = indexUrl;
        _blocklistUrl = blocklistUrl;
        _cacheRoot = cacheRoot;
        _fetcher = fetcher;
        _log = log;
    }

    /// <summary>拉取市场索引（带 ETag 缓存；断网 / 索引格式坏时退回同来源的旧缓存并带错误说明）。</summary>
    public async Task<MarketIndexFetchResult> FetchIndexAsync(CancellationToken cancellationToken = default)
    {
        var cachePath = Path.Combine(_cacheRoot, IndexCacheName);
        var meta = ReadMeta("index");
        var haveCache = meta is not null
            && string.Equals(meta.Source, _indexUrl, StringComparison.OrdinalIgnoreCase)
            && File.Exists(cachePath);
        var etag = haveCache ? meta!.ETag : null;

        try
        {
            var response = await _fetcher.FetchTextAsync(_indexUrl, etag, cancellationToken);
            if (response.NotModified)
            {
                if (!haveCache)
                {
                    throw new MarketFetchException("服务端回 304 但本地没有缓存。");
                }

                var cached = MarketIndexParser.Parse(File.ReadAllText(cachePath));
                return new MarketIndexFetchResult(cached, meta!.FetchedAt, FromCache: true, Error: null);
            }

            if (string.IsNullOrWhiteSpace(response.Body))
            {
                throw new MarketFetchException("市场索引为空。");
            }

            var parsed = MarketIndexParser.Parse(response.Body);
            var fetchedAt = DateTimeOffset.UtcNow;
            WriteCache(cachePath, "index", response.ETag, response.Body, fetchedAt);
            return new MarketIndexFetchResult(parsed, fetchedAt, FromCache: false, Error: null);
        }
        catch (Exception ex) when (ex is MarketFetchException or MarketIndexException or IOException)
        {
            if (haveCache)
            {
                try
                {
                    var cached = MarketIndexParser.Parse(File.ReadAllText(cachePath));
                    _log?.Invoke($"拉取市场索引失败，使用上次缓存：{ex.Message}");
                    return new MarketIndexFetchResult(cached, meta!.FetchedAt, FromCache: true, Error: ex.Message);
                }
                catch (Exception cacheError) when (cacheError is MarketIndexException or IOException)
                {
                    // 缓存也坏了 → 落到下面报错。
                }
            }

            _log?.Invoke($"拉取市场索引失败：{ex.Message}");
            return new MarketIndexFetchResult(null, null, FromCache: false, Error: ex.Message);
        }
    }

    /// <summary>拉取下架名单（失败退回缓存；没有缓存就是空名单）。</summary>
    public async Task<MarketBlocklistFetchResult> FetchBlocklistAsync(CancellationToken cancellationToken = default)
    {
        var cachePath = Path.Combine(_cacheRoot, BlocklistCacheName);
        var meta = ReadMeta("blocklist");
        var haveCache = meta is not null
            && string.Equals(meta.Source, _blocklistUrl, StringComparison.OrdinalIgnoreCase)
            && File.Exists(cachePath);

        if (string.IsNullOrWhiteSpace(_blocklistUrl))
        {
            return new MarketBlocklistFetchResult(PluginBlocklist.Empty, null, FromCache: false, Error: null);
        }

        try
        {
            var response = await _fetcher.FetchTextAsync(_blocklistUrl, null, cancellationToken);
            if (string.IsNullOrWhiteSpace(response.Body))
            {
                throw new MarketFetchException("下架名单为空。");
            }

            var parsed = PluginBlocklist.Parse(response.Body);
            var fetchedAt = DateTimeOffset.UtcNow;
            WriteCache(cachePath, "blocklist", response.ETag, response.Body, fetchedAt);
            return new MarketBlocklistFetchResult(parsed, fetchedAt, FromCache: false, Error: null);
        }
        catch (Exception ex) when (ex is MarketFetchException or MarketIndexException or IOException)
        {
            if (haveCache)
            {
                try
                {
                    _log?.Invoke($"拉取下架名单失败，使用上次缓存：{ex.Message}");
                    return new MarketBlocklistFetchResult(
                        PluginBlocklist.Parse(File.ReadAllText(cachePath)),
                        meta!.FetchedAt,
                        FromCache: true,
                        Error: ex.Message);
                }
                catch (Exception cacheError) when (cacheError is MarketIndexException or IOException)
                {
                    // 缓存也坏了 → 用空名单兜底。
                }
            }

            _log?.Invoke($"拉取下架名单失败：{ex.Message}");
            return new MarketBlocklistFetchResult(PluginBlocklist.Empty, null, FromCache: false, Error: ex.Message);
        }
    }

    /// <summary>下载插件包并校验 sha256；失败删除半成品并返回一行说明。</summary>
    public async Task<MarketDownloadResult> DownloadPackageAsync(
        MarketPlugin plugin,
        CancellationToken cancellationToken = default)
    {
        var downloads = Path.Combine(_cacheRoot, "downloads");
        var target = Path.Combine(downloads, $"{plugin.Id}_{plugin.Version}.ScreenMate");
        var temp = target + ".part";

        try
        {
            Directory.CreateDirectory(downloads);
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }

            await _fetcher.DownloadToFileAsync(plugin.Url, temp, PluginInstaller.MaxTotalBytes, cancellationToken);

            var actual = PluginPackageHash.ComputeSha256(temp);
            if (!string.Equals(actual, plugin.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(temp);
                return new MarketDownloadResult(null, "插件包校验失败（sha256 不符），已取消安装。");
            }

            File.Move(temp, target, overwrite: true);
            return new MarketDownloadResult(target, null);
        }
        catch (Exception ex) when (ex is MarketFetchException or IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
            return new MarketDownloadResult(null, $"下载插件包失败：{ex.Message}");
        }
    }

    private void WriteCache(string cachePath, string name, string? etag, string body, DateTimeOffset fetchedAt)
    {
        try
        {
            Directory.CreateDirectory(_cacheRoot);
            var temp = cachePath + ".tmp";
            File.WriteAllText(temp, body);
            File.Move(temp, cachePath, overwrite: true);

            var metaPath = Path.Combine(_cacheRoot, name + ".meta.json");
            var metaJson = JsonSerializer.Serialize(
                new { source = name == "index" ? _indexUrl : _blocklistUrl, etag, fetchedAt = fetchedAt.ToString("O") });
            var metaTemp = metaPath + ".tmp";
            File.WriteAllText(metaTemp, metaJson);
            File.Move(metaTemp, metaPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 写缓存失败不影响本次结果（只是下次还得重新拉）。
            _log?.Invoke($"写入市场缓存失败：{ex.Message}");
        }
    }

    private CacheMeta? ReadMeta(string name)
    {
        try
        {
            var path = Path.Combine(_cacheRoot, name + ".meta.json");
            if (!File.Exists(path))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var source = root.TryGetProperty("source", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            var etag = root.TryGetProperty("etag", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            DateTimeOffset? fetchedAt = root.TryGetProperty("fetchedAt", out var f)
                && f.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(f.GetString(), out var parsed)
                    ? parsed
                    : null;

            return source is null ? null : new CacheMeta(source, etag, fetchedAt);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // 临时文件删不掉不影响结果。
        }
    }

    private sealed record CacheMeta(string Source, string? ETag, DateTimeOffset? FetchedAt);
}
