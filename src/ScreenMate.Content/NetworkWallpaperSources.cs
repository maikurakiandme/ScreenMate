using System.Text.Json;
using ScreenMate.Core.Settings;

namespace ScreenMate.Content;

/// <summary>一张待下载的网络图片。</summary>
/// <param name="Url">图片直链（首选，优先 https）。</param>
/// <param name="FileName">缓存文件名（带日期 / 图片 id，刷新时替换旧集）。</param>
/// <param name="Credit">署名 / 版权说明（可空）。</param>
/// <param name="FallbackUrl">首选地址失败时再试的地址（可空，如必应 UHD → 1920x1080）。</param>
public sealed record NetworkImagePlan(
    string Url,
    string FileName,
    string? Credit,
    string? FallbackUrl = null);

/// <summary>
/// 网络壁纸来源的<strong>纯逻辑</strong>：下载计划（URL 构造 + 接口 JSON 解析 + 关键词过滤），不碰网络。
///
/// <para><b>来源选型（2026-12-18 重做，docs/design/44）</b>：国内可达、零配置、无时政 ——</para>
/// <list type="bullet">
/// <item><b>必应每日一图</b>：<c>cn.bing.com</c> 官方接口（zh-CN，近 8 天，UHD 3840×2160，失败回退 1920）；</item>
/// <item><b>小鸟壁纸</b>：<c>wp.birdpaper.com.cn</c> 国内图库三个静态分类 ——
/// 风景大片（cid=9）/ 小清新（15）/ 萌宠动物（14），原图高清、图片 CDN 优先 https。</item>
/// </list>
/// <para>旧的 Picsum / NASA 枚举值保留用于读取旧设置，<see cref="NormalizeSource" /> 把它们映射到新来源。
/// 标题 / 标签 / 署名里带政治、军事、娱乐八卦等关键词的条目一律过滤（<see cref="IsBlocked" />）。</para>
/// </summary>
public static class NetworkWallpaperSources
{
    /// <summary>每批保留的张数（够轮播，也不至于一次下太多）。</summary>
    public const int BatchCount = 8;

    /// <summary>必应接口（cn 国内版，返回近 8 天；urlbase 可拼 UHD）。</summary>
    public const string BingIndexUrl = "https://cn.bing.com/HPImageArchive.aspx?format=js&idx=0&n=8&mkt=zh-CN";

    /// <summary>小鸟壁纸列表接口（HTTP；图片 CDN 会升级成 https）。</summary>
    public const string BirdPaperListBase = "http://wp.birdpaper.com.cn/intf/GetListByCategory";

    private const int BirdPaperPageRange = 100;
    private const int BirdPaperFetchCount = 16;

    private static readonly string[] BlockedKeywords =
    {
        "政治", "政党", "选举", "政府", "主席", "总统", "总理", "领导人", "总书记",
        "意识形态", "革命", "抗议", "游行", "示威", "战争", "军事", "军队", "武器",
        "导弹", "航母", "战机", "国旗", "国徽", "党旗", "宗教", "明星", "美女模特",
        "politics", "political", "election", "protest", "war", "military", "weapon", "president",
    };

    /// <summary>旧枚举值（已停用的外国来源）归一化到新来源；新来源原样返回。</summary>
    public static WallpaperNetworkSource NormalizeSource(WallpaperNetworkSource source) => source switch
    {
        WallpaperNetworkSource.PicsumRandom => WallpaperNetworkSource.BirdPaperScenery,
        WallpaperNetworkSource.NasaEpic => WallpaperNetworkSource.BingDaily,
        _ => source,
    };

    /// <summary>分类 id（小鸟壁纸）；其它来源返回 null。</summary>
    public static int? BirdPaperCategoryId(WallpaperNetworkSource source) => source switch
    {
        WallpaperNetworkSource.BirdPaperScenery => 9,
        WallpaperNetworkSource.BirdPaperFresh => 15,
        WallpaperNetworkSource.BirdPaperAnimals => 14,
        _ => null,
    };

    /// <summary>
    /// 某来源的「清单」请求 URL（None 返回 null）。
    /// <paramref name="today" /> 与 <paramref name="variant" /> 只影响小鸟壁纸翻页（同一天手动刷新换一批）。
    /// </summary>
    public static string? IndexUrlFor(WallpaperNetworkSource source, DateTime today, int variant = 0)
    {
        source = NormalizeSource(source);
        if (source == WallpaperNetworkSource.BingDaily)
        {
            return BingIndexUrl;
        }

        var cid = BirdPaperCategoryId(source);
        if (cid is null)
        {
            return null;
        }

        // 页码按日期 + 刷新序号轮换（（日期 * 7 + variant * 13）% 100 + 1），
        // 100 页 × 16 张 = 1600 < 平台 2000 条上限，不会翻出空页。
        var page = 1 + ((today.DayOfYear * 7 + Math.Abs(variant) * 13) % BirdPaperPageRange);
        return $"{BirdPaperListBase}?cids={cid}&pageno={page}&count={BirdPaperFetchCount}";
    }

    /// <summary>按来源生成下载计划。</summary>
    /// <param name="source">来源。</param>
    /// <param name="indexJson">清单接口的响应（必应 / 小鸟壁纸必传；None 忽略）。</param>
    /// <param name="today">「今天」（小鸟壁纸翻页用；测试可注入固定值）。</param>
    public static IReadOnlyList<NetworkImagePlan> Plan(
        WallpaperNetworkSource source,
        string? indexJson,
        DateTime today)
    {
        source = NormalizeSource(source);
        return source switch
        {
            WallpaperNetworkSource.BingDaily => ParseBing(indexJson),
            WallpaperNetworkSource.BirdPaperScenery
                or WallpaperNetworkSource.BirdPaperFresh
                or WallpaperNetworkSource.BirdPaperAnimals => ParseBirdPaper(source, indexJson),
            _ => Array.Empty<NetworkImagePlan>(),
        };
    }

    /// <summary>解析必应清单（<c>HPImageArchive</c> 的 JSON）：优先 UHD，失败回退 1920 版。</summary>
    public static IReadOnlyList<NetworkImagePlan> ParseBing(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<NetworkImagePlan>();
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("images", out var images)
                || images.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<NetworkImagePlan>();
            }

            var plans = new List<NetworkImagePlan>();
            foreach (var image in images.EnumerateArray())
            {
                if (plans.Count >= BatchCount)
                {
                    break;
                }

                if (!image.TryGetProperty("url", out var urlElement))
                {
                    continue;
                }

                var relative = urlElement.GetString();
                if (string.IsNullOrWhiteSpace(relative))
                {
                    continue;
                }

                var startDate = image.TryGetProperty("startdate", out var dateElement)
                    ? dateElement.GetString() ?? "unknown"
                    : "unknown";
                var credit = image.TryGetProperty("copyright", out var copyrightElement)
                    ? copyrightElement.GetString()
                    : null;
                var title = image.TryGetProperty("title", out var titleElement)
                    ? titleElement.GetString()
                    : null;

                if (IsBlocked(title) || IsBlocked(credit))
                {
                    continue;
                }

                var normalUrl = $"https://cn.bing.com{relative}";
                string? uhdUrl = null;
                if (image.TryGetProperty("urlbase", out var baseElement))
                {
                    var urlBase = baseElement.GetString();
                    if (!string.IsNullOrWhiteSpace(urlBase))
                    {
                        uhdUrl = $"https://cn.bing.com{urlBase}_UHD.jpg";
                    }
                }

                plans.Add(new NetworkImagePlan(
                    uhdUrl ?? normalUrl,
                    $"bing-{startDate}.jpg",
                    string.IsNullOrWhiteSpace(title) ? credit : $"{title} · {credit}",
                    uhdUrl is null ? null : normalUrl));
            }

            return plans;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return Array.Empty<NetworkImagePlan>();
        }
    }

    /// <summary>解析小鸟壁纸分类列表（<c>data.list[]</c>）。</summary>
    public static IReadOnlyList<NetworkImagePlan> ParseBirdPaper(WallpaperNetworkSource source, string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<NetworkImagePlan>();
        }

        var cid = BirdPaperCategoryId(source);
        if (cid is null)
        {
            return Array.Empty<NetworkImagePlan>();
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("list", out var list)
                || list.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<NetworkImagePlan>();
            }

            var plans = new List<NetworkImagePlan>();
            foreach (var item in list.EnumerateArray())
            {
                if (plans.Count >= BatchCount)
                {
                    break;
                }

                var url = GetString(item, "url");
                if (string.IsNullOrWhiteSpace(url) || !IsImageUrl(url))
                {
                    continue;
                }

                var id = GetString(item, "id");
                var tag = GetString(item, "tag");
                var author = GetString(item, "author");
                var category = GetString(item, "category");
                if (IsBlocked(tag) || IsBlocked(category) || IsBlocked(author))
                {
                    continue;
                }

                var safeId = SanitizeId(id);
                if (safeId.Length == 0)
                {
                    continue;
                }

                var extension = Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant();
                if (extension is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp"))
                {
                    extension = ".jpg";
                }

                var httpsUrl = PreferHttps(url);
                plans.Add(new NetworkImagePlan(
                    httpsUrl,
                    $"bp-{cid}-{safeId}{extension}",
                    BuildCredit(category, tag, author),
                    httpsUrl == url ? null : url));
            }

            return plans;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or UriFormatException)
        {
            return Array.Empty<NetworkImagePlan>();
        }
    }

    /// <summary>标题 / 标签是否命中屏蔽词（政治、军事、八卦等）。</summary>
    public static bool IsBlocked(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (var keyword in BlockedKeywords)
        {
            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? BuildCredit(string? category, string? tag, string? author)
    {
        var parts = new[] { category, tag, author }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!.Trim())
            .ToList();
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private static string PreferHttps(string url)
        => url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? "https://" + url["http://".Length..]
            : url;

    private static bool IsImageUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // 只认小鸟壁纸自己的图片 CDN（接口是 HTTP，防元数据被篡改后把下载指向内网 / 陌生主机）。
        if (!uri.IsDefaultPort || !IsAllowedBirdPaperImageHost(uri.Host))
        {
            return false;
        }

        var ext = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        return ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp" or ".gif";
    }

    private static bool IsAllowedBirdPaperImageHost(string host)
        => host.Equals("cdn-hsyq-static.shanhutech.cn", StringComparison.OrdinalIgnoreCase)
            || host.Equals("img.birdpaper.com.cn", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".birdpaper.com.cn", StringComparison.OrdinalIgnoreCase);

    private static string SanitizeId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return string.Empty;
        }

        var chars = id.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray();
        return new string(chars);
    }
}
