using System.Globalization;
using System.Text.Json;

namespace ScreenMate.Plugins;

/// <summary>
/// places 设置类型的一个地点条目（规范见 docs/design/42 §2.2）。
///
/// <para>两种形态：自动定位（<c>Auto = true</c>）与具体地点（<c>Name</c> + 可选 <c>Region</c> + 坐标）。
/// 兼容旧版逗号分隔字符串时，地点可能只有 <c>Name</c> 而没有坐标（<see cref="HasCoordinates" /> = false）。</para>
/// </summary>
public sealed record PluginPlace(bool Auto, string Name, string? Region, double? Lat, double? Lon)
{
    /// <summary>自动定位条目（按当前网络位置）。</summary>
    public static PluginPlace AutoPlace { get; } = new(true, "自动定位", null, null, null);

    /// <summary>界面与卡片上显示的名称（<c>地区 · 名称</c>）。</summary>
    public string Label => Auto ? "自动定位" : CombineLabel(Name, Region);

    /// <summary>带坐标的具体地点（可直接使用，不需要再地理编码）。</summary>
    public bool HasCoordinates => !Auto && Lat is not null && Lon is not null;

    /// <summary>去重键：自动定位只有一个；带坐标按 3 位小数坐标；只有名称按名称。</summary>
    public string Key => Auto
        ? "auto"
        : HasCoordinates
            ? "place:" + Lat!.Value.ToString("F3", CultureInfo.InvariantCulture) + "," +
              Lon!.Value.ToString("F3", CultureInfo.InvariantCulture)
            : "name:" + Name;

    public static string CombineLabel(string name, string? region)
        => string.IsNullOrWhiteSpace(region) ? name : region!.Trim() + " · " + name;
}

/// <summary>
/// places 设置值的解析 / 归一化 / 序列化（纯逻辑，App 设置页与测试共用）。
/// 数组格式见 docs/design/42 §2.2；旧版逗号分隔字符串按「只有名称」的条目兼容读取。
/// </summary>
public static class PluginPlaceList
{
    private static readonly string[] AutoAliases = { "自动定位", "自动", "当前位置", "auto" };

    private static readonly char[] LegacySeparators = { ',', '，', '、', ';', '；', '\n' };

    /// <summary>把设置值解析成地点列表（数组或旧字符串；非法 / 重复条目自动丢弃）。</summary>
    public static IReadOnlyList<PluginPlace> Parse(JsonElement value, bool allowAuto)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            return ParseArray(value, allowAuto);
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return ParseLegacy(value.GetString() ?? string.Empty, allowAuto);
        }

        return Array.Empty<PluginPlace>();
    }

    /// <summary>旧版逗号分隔字符串 → 地点列表（自动定位别名照旧；其余只有名称、没有坐标）。</summary>
    public static IReadOnlyList<PluginPlace> ParseLegacy(string? text, bool allowAuto)
    {
        var result = new List<PluginPlace>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        foreach (var part in text.Split(LegacySeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            var item = part.Trim();
            if (item.Length == 0)
            {
                continue;
            }

            if (IsAutoAlias(item))
            {
                if (allowAuto)
                {
                    AddUnique(result, PluginPlace.AutoPlace);
                }
            }
            else
            {
                var name = item.Length > PluginStandard.MaxPlaceNameLength
                    ? item[..PluginStandard.MaxPlaceNameLength]
                    : item;
                AddUnique(result, new PluginPlace(false, name, null, null, null));
            }

            if (result.Count >= PluginStandard.MaxPlaceItems)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>地点列表 → 设置 JSON（只写规范字段：kind / name / region / lat / lon）。</summary>
    public static JsonElement ToJson(IReadOnlyList<PluginPlace> places)
    {
        var entries = new List<Dictionary<string, object?>>();
        foreach (var place in places)
        {
            if (place.Auto)
            {
                entries.Add(new Dictionary<string, object?> { ["kind"] = "auto" });
                continue;
            }

            var entry = new Dictionary<string, object?>
            {
                ["kind"] = "place",
                ["name"] = place.Name,
            };
            if (!string.IsNullOrWhiteSpace(place.Region))
            {
                entry["region"] = place.Region!.Trim();
            }

            if (place.Lat is { } lat && place.Lon is { } lon)
            {
                entry["lat"] = lat;
                entry["lon"] = lon;
            }

            entries.Add(entry);
        }

        return JsonSerializer.SerializeToElement(entries);
    }

    /// <summary>
    /// 追加一个地点（违反约束时返回 false）：不允许自动定位则拒绝自动项；自动定位最多一个；
    /// 重复地点与已满（<see cref="PluginStandard.MaxPlaceItems" />）都拒绝。
    /// </summary>
    public static bool TryAdd(List<PluginPlace> places, PluginPlace place, bool allowAuto)
    {
        if (place.Auto && !allowAuto)
        {
            return false;
        }

        if (places.Count >= PluginStandard.MaxPlaceItems)
        {
            return false;
        }

        var key = place.Key;
        if (places.Any(p => string.Equals(p.Key, key, StringComparison.Ordinal)))
        {
            return false;
        }

        places.Add(place);
        return true;
    }

    /// <summary>是否已经包含自动定位条目。</summary>
    public static bool HasAuto(IEnumerable<PluginPlace> places) => places.Any(p => p.Auto);

    private static IReadOnlyList<PluginPlace> ParseArray(JsonElement array, bool allowAuto)
    {
        var result = new List<PluginPlace>();
        foreach (var entry in array.EnumerateArray())
        {
            if (result.Count >= PluginStandard.MaxPlaceItems)
            {
                break;
            }

            if (entry.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var kind = ReadString(entry, "kind");
            if (string.Equals(kind, "auto", StringComparison.OrdinalIgnoreCase))
            {
                if (allowAuto)
                {
                    AddUnique(result, PluginPlace.AutoPlace);
                }

                continue;
            }

            var name = (ReadString(entry, "name") ?? string.Empty).Trim();
            if (name.Length == 0 || name.Length > PluginStandard.MaxPlaceNameLength)
            {
                continue;
            }

            var region = (ReadString(entry, "region") ?? string.Empty).Trim();
            if (region.Length > PluginStandard.MaxPlaceRegionLength)
            {
                region = region[..PluginStandard.MaxPlaceRegionLength];
            }

            var lat = ReadCoordinate(entry, "lat");
            var lon = ReadCoordinate(entry, "lon");
            var hasPoint = lat is not null && lon is not null;
            var hasAnyCoordinate = entry.TryGetProperty("lat", out _) || entry.TryGetProperty("lon", out _);
            if (hasAnyCoordinate && !hasPoint)
            {
                // 声明了坐标但非法：整条丢弃（不要退化成「只有名称」的条目）。
                continue;
            }

            AddUnique(result, new PluginPlace(
                false,
                name,
                region.Length == 0 ? null : region,
                hasPoint ? lat : null,
                hasPoint ? lon : null));
        }

        return result;
    }

    private static void AddUnique(List<PluginPlace> result, PluginPlace place)
    {
        if (result.Any(p => string.Equals(p.Key, place.Key, StringComparison.Ordinal)))
        {
            return;
        }

        if (place.Auto && result.Any(p => p.Auto))
        {
            return;
        }

        result.Add(place);
    }

    private static bool IsAutoAlias(string text)
    {
        foreach (var alias in AutoAliases)
        {
            if (string.Equals(text, alias, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? ReadString(JsonElement entry, string name)
        => entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static double? ReadCoordinate(JsonElement entry, string name)
    {
        if (!entry.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number
            || !value.TryGetDouble(out var number) || double.IsNaN(number) || double.IsInfinity(number))
        {
            return null;
        }

        var limit = name == "lat" ? 90 : 180;
        return number < -limit || number > limit ? null : number;
    }
}
