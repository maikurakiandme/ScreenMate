using System.Text.Json;
using ScreenMate.Core.Net;

namespace ScreenMate.Core.Places;

/// <summary>地点候选（设置页搜索框里的一条；<see cref="Label" /> = 地区 · 名称）。</summary>
public sealed record PlaceCandidate(string Name, string Region, double Lat, double Lon)
{
    public string Label => string.IsNullOrWhiteSpace(Region) ? Name : Region + " · " + Name;
}

/// <summary>
/// 地点候选的解析规则（纯逻辑，可单测；docs/design/42 §2.2 的 places 设置项使用）。
///
/// <para>只保留行政区域级别（城市 / 区县 / 州省 / 国家）：车站、园区、POI 不是「看天气的地点」，
/// 一律过滤掉。地区串会去掉与名称重复或被名称包含的行政段，并省略「中国」。</para>
/// </summary>
public static class PlaceSearchFormat
{
    public const int MaxCandidates = 6;

    private static readonly HashSet<string> PhotonAdminTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "city", "district", "county", "state", "country", "municipality",
    };

    /// <summary>Open-Meteo geocoding 响应 → 候选列表。</summary>
    public static IReadOnlyList<PlaceCandidate> ParseOpenMeteo(string json, int limit = MaxCandidates)
    {
        var result = new List<PlaceCandidate>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("results", out var results)
                || results.ValueKind != JsonValueKind.Array)
            {
                return result;
            }

            foreach (var hit in results.EnumerateArray())
            {
                if (result.Count >= limit)
                {
                    break;
                }

                if (hit.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var name = (ReadString(hit, "name") ?? string.Empty).Trim();
                var lat = ReadCoordinate(hit, "latitude", 90);
                var lon = ReadCoordinate(hit, "longitude", 180);
                if (name.Length == 0 || lat is null || lon is null)
                {
                    continue;
                }

                var region = BuildRegion(name, new[]
                {
                    ReadString(hit, "admin1"),
                    ReadString(hit, "admin2"),
                    ReadString(hit, "country"),
                });
                AddUnique(result, new PlaceCandidate(name, region, lat.Value, lon.Value));
            }
        }
        catch (JsonException)
        {
            // 返回不是 JSON / 结构变了：当作没有候选，不把异常抛给设置页。
        }

        return result;
    }

    /// <summary>Photon 响应 → 候选列表（只留行政区域级别，排除 house / street / POI）。</summary>
    public static IReadOnlyList<PlaceCandidate> ParsePhoton(string json, int limit = MaxCandidates)
    {
        var result = new List<PlaceCandidate>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("features", out var features)
                || features.ValueKind != JsonValueKind.Array)
            {
                return result;
            }

            foreach (var feature in features.EnumerateArray())
            {
                if (result.Count >= limit)
                {
                    break;
                }

                if (feature.ValueKind != JsonValueKind.Object
                    || !feature.TryGetProperty("properties", out var props)
                    || props.ValueKind != JsonValueKind.Object
                    || !feature.TryGetProperty("geometry", out var geometry)
                    || geometry.ValueKind != JsonValueKind.Object
                    || !geometry.TryGetProperty("coordinates", out var coords)
                    || coords.ValueKind != JsonValueKind.Array
                    || coords.GetArrayLength() < 2)
                {
                    continue;
                }

                var type = ReadString(props, "type");
                var osmValue = ReadString(props, "osm_value");
                var adminType = type is not null && PhotonAdminTypes.Contains(type)
                    ? type
                    : osmValue is not null && PhotonAdminTypes.Contains(osmValue) ? osmValue : null;
                if (adminType is null)
                {
                    continue;
                }

                var name = (ReadString(props, "name") ?? string.Empty).Trim();
                if (name.Length == 0)
                {
                    continue;
                }

                var lat = ReadNumber(coords[1], 90);
                var lon = ReadNumber(coords[0], 180);
                if (lat is null || lon is null)
                {
                    continue;
                }

                var region = BuildRegion(name, new[]
                {
                    ReadString(props, "state"),
                    ReadString(props, "city"),
                    ReadString(props, "country"),
                });
                AddUnique(result, new PlaceCandidate(name, region, lat.Value, lon.Value));
            }
        }
        catch (JsonException)
        {
            // 同 ParseOpenMeteo：结构不对就当作没有候选。
        }

        return result;
    }

    /// <summary>
    /// 拼地区说明：去掉空值 / 与名称重复 / 被名称包含的行政段；互相包含的只留第一个；
    /// 已有其它地区时省略「中国」。
    /// </summary>
    private static string BuildRegion(string name, IEnumerable<string?> parts)
    {
        var kept = new List<string>();
        bool IsSameOrContainsName(string part, string value)
            => string.Equals(part, value, StringComparison.OrdinalIgnoreCase)
                || part.StartsWith(value, StringComparison.OrdinalIgnoreCase)
                || value.StartsWith(part, StringComparison.OrdinalIgnoreCase);

        foreach (var raw in parts)
        {
            var part = (raw ?? string.Empty).Trim();
            if (part.Length == 0 || IsSameOrContainsName(part, name))
            {
                continue;
            }

            if (kept.Any(existing => IsSameOrContainsName(part, existing)))
            {
                continue;
            }

            kept.Add(part);
        }

        // 中文界面里「中国」是默认国家，不占地区说明；外国地点保留国家。
        kept.RemoveAll(part => string.Equals(part, "中国", StringComparison.OrdinalIgnoreCase));

        return string.Join(" · ", kept);
    }

    private static void AddUnique(List<PlaceCandidate> result, PlaceCandidate candidate)
    {
        foreach (var existing in result)
        {
            if (!string.Equals(existing.Name, candidate.Name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // 同名且坐标相近（<1 个经纬度 ≈ 100km）→ 同一个地方（如「上海市」的 state 与 district 两条）。
            if (Math.Abs(existing.Lat - candidate.Lat) < 1 && Math.Abs(existing.Lon - candidate.Lon) < 1)
            {
                return;
            }
        }

        result.Add(candidate);
    }

    private static string? ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static double? ReadCoordinate(JsonElement element, string name, double limit)
        => element.TryGetProperty(name, out var value) ? ReadNumber(value, limit) : null;

    private static double? ReadNumber(JsonElement value, double limit)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var number)
            || double.IsNaN(number) || double.IsInfinity(number)
            || number < -limit || number > limit)
        {
            return null;
        }

        return number;
    }
}

/// <summary>
/// 地点候选搜索（宿主设置页用）：CJK 查询优先 Photon（行政区覆盖好），无结果 / 失败时回退
/// Open-Meteo 地理编码；非 CJK 反之。两个端点都走 <see cref="NetProxy" />（禁内网 / 超时 / 响应上限），
/// 端点固定在宿主代码里，不接受 manifest 传 URL。
/// </summary>
public sealed class PlaceSearchService
{
    private const int RequestTimeoutMs = 8000;

    private readonly NetProxy _proxy;

    public PlaceSearchService(NetProxy? proxy = null)
    {
        _proxy = proxy ?? new NetProxy();
    }

    public static bool ContainsCjk(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        foreach (var ch in text)
        {
            if (ch >= '\u4e00' && ch <= '\u9fff')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>搜索候选；空查询返回空列表，两个数据源都失败时抛出异常（调用方显示提示）。</summary>
    public async Task<IReadOnlyList<PlaceCandidate>> SearchAsync(string? query, CancellationToken cancellationToken = default)
    {
        var q = (query ?? string.Empty).Trim();
        if (q.Length == 0)
        {
            return Array.Empty<PlaceCandidate>();
        }

        if (q.Length > 60)
        {
            q = q[..60];
        }

        var cjk = ContainsCjk(q);
        var primary = cjk ? FetchPhotonAsync(q, cancellationToken) : FetchOpenMeteoAsync(q, cancellationToken);
        var first = await primary.ConfigureAwait(false);
        if (first.Ok && first.Items.Count > 0)
        {
            return first.Items;
        }

        var second = cjk
            ? await FetchOpenMeteoAsync(q, cancellationToken).ConfigureAwait(false)
            : await FetchPhotonAsync(q, cancellationToken).ConfigureAwait(false);

        if (!first.Ok && !second.Ok)
        {
            throw new InvalidOperationException(first.Error ?? second.Error ?? "搜索失败");
        }

        return second.Items.Count > 0 ? second.Items : first.Items;
    }

    private Task<FetchResult> FetchOpenMeteoAsync(string query, CancellationToken cancellationToken)
    {
        var url = "https://geocoding-api.open-meteo.com/v1/search?count=8&language=zh&format=json&name=" +
            Uri.EscapeDataString(query);
        return FetchAsync(url, PlaceSearchFormat.ParseOpenMeteo, cancellationToken);
    }

    private Task<FetchResult> FetchPhotonAsync(string query, CancellationToken cancellationToken)
    {
        var url = "https://photon.komoot.io/api/?limit=8&q=" + Uri.EscapeDataString(query);
        return FetchAsync(url, PlaceSearchFormat.ParsePhoton, cancellationToken);
    }

    private async Task<FetchResult> FetchAsync(
        string url,
        Func<string, int, IReadOnlyList<PlaceCandidate>> parse,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await _proxy.FetchAsync(
                new NetFetchRequest(url, "GET", null, null, RequestTimeoutMs),
                cancellationToken).ConfigureAwait(false);
            if (!response.Ok)
            {
                return new FetchResult(false, Array.Empty<PlaceCandidate>(), response.Error ?? "请求失败");
            }

            return new FetchResult(true, parse(response.Body, PlaceSearchFormat.MaxCandidates), null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new FetchResult(false, Array.Empty<PlaceCandidate>(), ex.Message);
        }
    }

    private sealed record FetchResult(bool Ok, IReadOnlyList<PlaceCandidate> Items, string? Error);
}
