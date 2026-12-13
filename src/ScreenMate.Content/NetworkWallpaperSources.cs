using ScreenMate.Core.Settings;

namespace ScreenMate.Content;

/// <summary>一张待下载的网络图片。</summary>
/// <param name="Url">图片直链。</param>
/// <param name="FileName">缓存文件名（按日期命名，刷新时替换旧集）。</param>
/// <param name="Credit">署名 / 版权说明（可空）。</param>
public sealed record NetworkImagePlan(string Url, string FileName, string? Credit);

/// <summary>
/// 网络壁纸来源的<strong>纯逻辑</strong>：下载计划（URL 构造 + 接口 JSON 解析），不碰网络。
///
/// <para><b>来源选型（2026-12-12，用户约束「零配置」——不注册、不登录、不填 key）</b>：
/// 三个候选全部实测可用 ——</para>
/// <list type="bullet">
/// <item><b>必应每日图片</b>：<c>HPImageArchive</c> 接口直接给近 8 天的 1920×1080 图 + 版权说明，无需 key；</item>
/// <item><b>随机美图</b>：Lorem Picsum 的按种子直链（同一日期同一张），无需 key；</item>
/// <item><b>地球每日照</b>：NASA EPIC 公开接口（当日地球全景 PNG），无需 key。</item>
/// </list>
/// <para>要 key 的（Unsplash / Pexels / Pixabay / Wallhaven）都不收：装上就能用是硬要求。
/// 接口响应的解析在这里（fixture 可单测），下载与缓存在 <c>NetworkWallpaperCache</c>。</para>
/// </summary>
public static class NetworkWallpaperSources
{
    /// <summary>随机美图每天的张数（与必应的 8 天同量级，够轮播）。</summary>
    public const int PicsumCount = 8;

    /// <summary>必应接口（返回近 8 天；url 字段是相对 bing.com 的路径）。</summary>
    public const string BingIndexUrl = "https://www.bing.com/HPImageArchive.aspx?format=js&idx=0&n=8";

    /// <summary>NASA EPIC 接口（最近的地球照清单）。</summary>
    public const string EpicIndexUrl = "https://epic.gsfc.nasa.gov/api/natural";

    /// <summary>某来源的「下载清单」请求 URL（None 返回 null；Picsum 无清单接口，直链即计划）。</summary>
    public static string? IndexUrlFor(WallpaperNetworkSource source) => source switch
    {
        WallpaperNetworkSource.BingDaily => BingIndexUrl,
        WallpaperNetworkSource.NasaEpic => EpicIndexUrl,
        _ => null,
    };

    /// <summary>按来源生成下载计划。</summary>
    /// <param name="source">来源。</param>
    /// <param name="indexJson">清单接口的响应（Bing / EPIC 必传；Picsum 忽略）。</param>
    /// <param name="today">「今天」（Picsum 的种子日期；测试可注入固定值）。</param>
    /// <returns>待下载图片列表（顺序 = 轮播顺序）。</returns>
    public static IReadOnlyList<NetworkImagePlan> Plan(
        WallpaperNetworkSource source,
        string? indexJson,
        DateTime today)
    {
        return source switch
        {
            WallpaperNetworkSource.BingDaily => ParseBing(indexJson),
            WallpaperNetworkSource.PicsumRandom => PlanPicsum(today),
            WallpaperNetworkSource.NasaEpic => ParseEpic(indexJson),
            _ => Array.Empty<NetworkImagePlan>(),
        };
    }

    /// <summary>
    /// 随机美图的下载计划：按日期取种子（同一天刷新拿到同一批图，不重复换）。
    /// 直链跟随重定向到具体图，无需清单接口。
    /// </summary>
    public static IReadOnlyList<NetworkImagePlan> PlanPicsum(DateTime today)
    {
        var seedBase = today.ToString("yyyyMMdd");
        var plans = new List<NetworkImagePlan>(PicsumCount);
        for (var i = 1; i <= PicsumCount; i++)
        {
            plans.Add(new NetworkImagePlan(
                $"https://picsum.photos/seed/sm-{seedBase}-{i}/1920/1080",
                $"picsum-{seedBase}-{i}.jpg",
                null));
        }

        return plans;
    }

    /// <summary>解析必应清单（<c>HPImageArchive</c> 的 JSON）。</summary>
    public static IReadOnlyList<NetworkImagePlan> ParseBing(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<NetworkImagePlan>();
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("images", out var images)
                || images.ValueKind != System.Text.Json.JsonValueKind.Array)
            {
                return Array.Empty<NetworkImagePlan>();
            }

            var plans = new List<NetworkImagePlan>();
            foreach (var image in images.EnumerateArray())
            {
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

                plans.Add(new NetworkImagePlan(
                    $"https://www.bing.com{relative}",
                    $"bing-{startDate}.jpg",
                    credit));
            }

            return plans;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return Array.Empty<NetworkImagePlan>();
        }
    }

    /// <summary>
    /// 解析 EPIC 清单：每个条目给 <c>image</c>（文件名主体）与 <c>date</c>（拍摄时间），
    /// 直链由 archive 路径规则拼出（<c>/archive/natural/{yyyy}/{MM}/{dd}/png/{image}.png</c>）。
    /// </summary>
    public static IReadOnlyList<NetworkImagePlan> ParseEpic(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<NetworkImagePlan>();
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array)
            {
                return Array.Empty<NetworkImagePlan>();
            }

            var plans = new List<NetworkImagePlan>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("image", out var imageElement))
                {
                    continue;
                }

                var name = imageElement.GetString();
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                // date 形如 "2026-12-10 00:08:31" → 归档目录按 yyyy/MM/dd。
                if (!item.TryGetProperty("date", out var dateElement)
                    || !DateTime.TryParse(dateElement.GetString(), out var taken))
                {
                    continue;
                }

                var archive = $"https://epic.gsfc.nasa.gov/archive/natural/{taken:yyyy}/{taken:MM}/{taken:dd}/png";
                plans.Add(new NetworkImagePlan(
                    $"{archive}/{name}.png",
                    $"epic-{name}.png",
                    "NASA EPIC"));
            }

            return plans;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return Array.Empty<NetworkImagePlan>();
        }
    }
}
