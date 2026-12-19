using System.Text.Json;

using ScreenMate.Core.Tray;
using ScreenMate.Core.Update;

namespace ScreenMate.Plugins;

/// <summary>manifest 里声明的一个控制台入口（设置窗口的「打开控制台」按钮）。</summary>
public sealed record PluginConsoleLink(string Label, string Url);

/// <summary>manifest 里声明的一个密钥项（值由宿主代持，插件永远拿不到明文）。</summary>
/// <param name="Key">密钥名（插件用它向宿主请求「带密钥的请求」）。</param>
/// <param name="Label">设置窗口里显示的名字（简短名称，如「MiniMax 订阅 Key」）。</param>
/// <param name="ConsoleLinks">去哪里拿这个密钥（国内/国际账号的页面不同，可给多个入口）。</param>
/// <param name="ProbeUrl">「测试连接」用的探测地址（可空）。</param>
/// <param name="Hosts">允许带这个密钥请求的域名白名单（精确匹配，忽略大小写）。</param>
/// <param name="UrlPrefixes">
/// 允许带这个密钥请求的 **URL 前缀**白名单（可选，docs/design/15）。
/// 声明后宿主强制要求请求 URL 命中前缀——只给域名白名单的话，
/// 插件（或冒用插件身份的人）能用这个 Key 请求该域名下的任意路径。
/// 未声明时回退到 <paramref name="Hosts"/> 的域名级判定（兼容旧插件）。
/// </param>
/// <param name="Description">设置行说明（这个 Key 是什么 / 去哪拿；可空）。</param>
public sealed record PluginSecret(
    string Key,
    string Label,
    IReadOnlyList<PluginConsoleLink> ConsoleLinks,
    string? ProbeUrl,
    IReadOnlyList<string> Hosts,
    IReadOnlyList<string>? UrlPrefixes = null,
    string? AuthHeader = null,
    string? AuthPrefix = null,
    string? Description = null)
{
    /// <summary>实际生效的 URL 前缀白名单（没声明就是空 → 走域名级判定）。</summary>
    public IReadOnlyList<string> EffectiveUrlPrefixes => UrlPrefixes ?? Array.Empty<string>();

    /// <summary>鉴权请求头名（缺省 Authorization）。</summary>
    public string EffectiveAuthHeader => string.IsNullOrWhiteSpace(AuthHeader) ? "Authorization" : AuthHeader!;

    /// <summary>鉴权值前缀（缺省 Bearer ；空串 = 直接放原始密钥，如智谱用量接口）。</summary>
    public string EffectiveAuthPrefix => AuthPrefix ?? "Bearer ";
}

/// <summary>manifest 中声明的单个设置项（default 已按类型归一化，保证是合法值）。</summary>
public sealed record PluginSetting(
    string Key,
    string Type,
    string Label,
    JsonElement Default,
    IReadOnlyList<string> Options,
    string? Description = null,
    IReadOnlyDictionary<string, string>? OptionLabels = null,
    bool AllowAuto = false)
{
    public bool IsBoolean => string.Equals(Type, "boolean", StringComparison.OrdinalIgnoreCase);

    public bool IsNumber => string.Equals(Type, "number", StringComparison.OrdinalIgnoreCase);

    public bool IsSelect => string.Equals(Type, "select", StringComparison.OrdinalIgnoreCase);

    public bool IsPlaces => string.Equals(Type, "places", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// select 选项的用户可读名称（manifest 的 <c>optionLabels</c>；缺省或漏项时回退为存储值本身）。
    /// 存储与插件拿到的 <c>ctx.settings</c> 始终是原始 option 值。
    /// </summary>
    public string OptionLabel(string optionValue)
    {
        if (OptionLabels is not null && OptionLabels.TryGetValue(optionValue, out var label) && !string.IsNullOrWhiteSpace(label))
        {
            return label;
        }

        return optionValue;
    }
}

/// <summary>
/// 插件 manifest.json 的强类型视图（规范见 docs/design/42-plugin-standard.md，
/// 契约细节见 docs/design/02-plugin-api-v1.md）。
/// </summary>
/// <param name="Theme">
/// 品牌 / 数据主题（provider id → 主题）。<b>颜色只有这一份来源</b>：副屏 JS 与宿主托盘都读它，
/// 避免两边各写一份常量又对不上（docs/archive/25 根因①）。老 manifest 没有这个字段照常加载。
/// </param>
/// <param name="Author">作者/发布者（规范建议必填；解析层兼容缺省）。</param>
/// <param name="Homepage">主页或发布页（https）。</param>
/// <param name="License">许可证标识（SPDX 风格，如 MIT）。</param>
/// <param name="Category">分类（插件清单 / 市场分组用，白名单见 <see cref="PluginStandard.SupportedCategories"/>）。</param>
/// <param name="Tags">标签（≤8 个，每个 ≤24 字）。</param>
/// <param name="MinAppVersion">要求的最低宿主版本（semver）；宿主低于它时加载器跳过该插件。</param>
/// <param name="Screenshot">市场截图的相对路径（可选；png / jpg / jpeg / webp，≤512KB；见 docs/design/42 §二）。</param>
public sealed record PluginManifest(
    string Id,
    string Name,
    string Version,
    int ApiVersion,
    string Entry,
    string? Style,
    int Width,
    int Height,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<PluginSetting> Settings,
    IReadOnlyList<PluginSecret> Secrets,
    string? Description = null,
    string? Icon = null,
    IReadOnlyDictionary<string, TrayProviderTheme>? Theme = null,
    string? IconGlyph = null,
    int MinWidth = 0,
    int MinHeight = 0,
    string? Author = null,
    string? Homepage = null,
    string? License = null,
    string? Category = null,
    IReadOnlyList<string>? Tags = null,
    string? MinAppVersion = null,
    string? Screenshot = null);

public sealed class PluginManifestException(string message) : Exception(message);

public static class PluginManifestParser
{
    public const int SupportedApiVersion = PluginStandard.SupportedApiVersion;

    public static PluginManifest Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new PluginManifestException("manifest 必须是一个 JSON 对象。");
        }

        var id = RequiredString(root, "id");
        if (!PluginStandard.IsValidId(id))
        {
            throw new PluginManifestException(
                $"插件 id 非法：{id}（只允许小写字母、数字、点、横线、下划线，以字母或数字开头，≤{PluginStandard.MaxIdLength} 个字符）。");
        }

        var name = RequiredString(root, "name").Trim();
        if (name.Length > PluginStandard.MaxNameLength)
        {
            throw new PluginManifestException($"插件 {id} 的 name 过长（≤{PluginStandard.MaxNameLength} 字）。");
        }

        var version = RequiredString(root, "version").Trim();
        if (!PluginStandard.IsStrictSemVer(version) || !SemanticVersion.TryParse(version, out _))
        {
            throw new PluginManifestException($"插件 {id} 的 version 不是合法的语义化版本：{version}（应形如 1.2.0）。");
        }

        var entry = RequiredString(root, "entry");
        if (!PluginStandard.IsSafeRelativePath(entry))
        {
            throw new PluginManifestException($"插件 {id} 的 entry 路径非法：{entry}（必须是插件根内的相对路径）。");
        }

        if (!root.TryGetProperty("apiVersion", out var av) || av.ValueKind != JsonValueKind.Number
            || !av.TryGetInt32(out var apiVersion))
        {
            throw new PluginManifestException($"插件 {id} 的 manifest 缺少 apiVersion，已拒载。");
        }

        if (apiVersion != SupportedApiVersion)
        {
            throw new PluginManifestException($"插件 {id} 的 apiVersion={apiVersion}，宿主支持 {SupportedApiVersion}，已拒载。");
        }

        var width = 1;
        var height = 1;
        if (root.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Object)
        {
            if (size.TryGetProperty("w", out var w))
            {
                width = ReadGridSpan(id, "size.w", w);
            }

            if (size.TryGetProperty("h", out var h))
            {
                height = ReadGridSpan(id, "size.h", h);
            }
        }

        // 可选：最小尺寸（CSS 像素，自由布局缩放时不得小于它；0 = 不声明）。
        var minWidth = 0;
        var minHeight = 0;
        if (root.TryGetProperty("minSize", out var minSize) && minSize.ValueKind == JsonValueKind.Object)
        {
            if (minSize.TryGetProperty("w", out var mw))
            {
                minWidth = ReadMinSize(id, "minSize.w", mw);
            }

            if (minSize.TryGetProperty("h", out var mh))
            {
                minHeight = ReadMinSize(id, "minSize.h", mh);
            }
        }

        var permissions = ParsePermissions(id, root);

        var settings = ParseSettings(id, root);
        var secrets = ParseSecrets(id, root);

        var style = OptionalString(root, "style");
        if (style is not null)
        {
            if (!PluginStandard.IsSafeRelativePath(style))
            {
                throw new PluginManifestException($"插件 {id} 的 style 路径非法：{style}（必须是插件根内的相对路径）。");
            }
        }

        return new PluginManifest(
            id,
            name,
            version,
            apiVersion,
            entry,
            style,
            width,
            height,
            permissions,
            settings,
            secrets,
            ParseDescription(id, root),
            ParseIcon(root),
            ParseTheme(root),
            ParseIconGlyph(id, root),
            minWidth,
            minHeight,
            ParseAuthor(id, root),
            ParseHomepage(id, root),
            ParseLicense(id, root),
            ParseCategory(id, root),
            ParseTags(id, root),
            ParseMinAppVersion(id, root),
            ParseScreenshot(id, root));
    }

    /// <summary>
    /// 把 manifest 里的 <c>iconGlyph</c>（四位十六进制码位）转成真正的字符。
    /// </summary>
    /// <param name="hex">码位文本，如 <c>E787</c>。</param>
    /// <returns>单字符字符串；格式不对返回 null（调用方回退到 emoji / 首字）。</returns>
    public static string? GlyphFromHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return null;
        }

        var text = hex.Trim();
        if (text.StartsWith("U+", StringComparison.OrdinalIgnoreCase))
        {
            text = text[2..];
        }

        if (text.Length != 4 || !ushort.TryParse(text, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var code))
        {
            return null;
        }

        return ((char)code).ToString();
    }

    // ---- 字段解析与校验 ---------------------------------------------------------

    private static int ReadGridSpan(string id, string field, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var span)
            || span < 1 || span > PluginStandard.MaxGridSpan)
        {
            throw new PluginManifestException(
                $"插件 {id} 的 {field} 必须是 1..{PluginStandard.MaxGridSpan} 的整数。");
        }

        return span;
    }

    private static int ReadMinSize(string id, string field, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var pixels)
            || pixels < 0 || pixels > PluginStandard.MaxMinSize)
        {
            throw new PluginManifestException(
                $"插件 {id} 的 {field} 必须是 0..{PluginStandard.MaxMinSize} 的整数（CSS 像素）。");
        }

        return pixels;
    }

    private static IReadOnlyList<string> ParsePermissions(string id, JsonElement root)
    {
        var permissions = new List<string>();
        if (!root.TryGetProperty("permissions", out var perms) || perms.ValueKind == JsonValueKind.Null)
        {
            return permissions;
        }

        if (perms.ValueKind != JsonValueKind.Array)
        {
            throw new PluginManifestException($"插件 {id} 的 permissions 必须是字符串数组。");
        }

        foreach (var item in perms.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw new PluginManifestException($"插件 {id} 的 permissions 只能包含字符串。");
            }

            var permission = (item.GetString() ?? string.Empty).Trim();
            if (!PluginStandard.IsSupportedPermission(permission))
            {
                throw new PluginManifestException(
                    $"插件 {id} 声明了不支持的能力：{permission}（支持：{string.Join(" / ", PluginStandard.SupportedPermissions)}）。");
            }

            if (!permissions.Contains(permission, StringComparer.OrdinalIgnoreCase))
            {
                permissions.Add(permission.ToLowerInvariant());
            }
        }

        return permissions;
    }

    private static IReadOnlyList<PluginSetting> ParseSettings(string id, JsonElement root)
    {
        var settings = new List<PluginSetting>();
        if (!root.TryGetProperty("settings", out var settingsEl) || settingsEl.ValueKind == JsonValueKind.Null)
        {
            return settings;
        }

        if (settingsEl.ValueKind != JsonValueKind.Array)
        {
            throw new PluginManifestException($"插件 {id} 的 settings 必须是数组。");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in settingsEl.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new PluginManifestException($"插件 {id} 的 settings 里每一项都必须是对象。");
            }

            var key = OptionalString(item, "key")?.Trim();
            if (string.IsNullOrEmpty(key) || !PluginStandard.IsValidSettingKey(key))
            {
                throw new PluginManifestException(
                    $"插件 {id} 有一个设置项的 key 非法：{key ?? "(缺失)"}（字母开头，字母/数字/横线/下划线，≤{PluginStandard.MaxSettingKeyLength}）。");
            }

            if (!seen.Add(key))
            {
                throw new PluginManifestException($"插件 {id} 的设置项 key 重复：{key}。");
            }

            var type = (OptionalString(item, "type") ?? "string").Trim().ToLowerInvariant();
            if (!PluginStandard.IsSupportedSettingType(type))
            {
                throw new PluginManifestException(
                    $"插件 {id} 的设置项 {key} 类型不支持：{type}（支持：{string.Join(" / ", PluginStandard.SupportedSettingTypes)}）。");
            }

            var label = OptionalString(item, "label")?.Trim();
            if (string.IsNullOrEmpty(label))
            {
                label = key;
            }

            var options = new List<string>();
            if (item.TryGetProperty("options", out var opts) && opts.ValueKind == JsonValueKind.Array)
            {
                foreach (var option in opts.EnumerateArray())
                {
                    if (option.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(option.GetString()))
                    {
                        throw new PluginManifestException($"插件 {id} 的设置项 {key} 的 options 只能包含非空字符串。");
                    }

                    options.Add(option.GetString()!);
                }
            }

            if (type == "select" && options.Count == 0)
            {
                throw new PluginManifestException($"插件 {id} 的设置项 {key} 是 select，必须提供非空的 options。");
            }

            var description = OptionalString(item, "description")?.Trim();
            if (description is { Length: > PluginStandard.MaxSettingDescriptionLength })
            {
                throw new PluginManifestException(
                    $"插件 {id} 的设置项 {key} 的 description 过长（≤{PluginStandard.MaxSettingDescriptionLength} 字）。");
            }

            var optionLabels = ParseOptionLabels(id, key, type, item, options);
            var allowAuto = ParseAllowAuto(id, key, type, item);
            var def = NormalizeSettingDefault(id, key, type, item, options, allowAuto);
            settings.Add(new PluginSetting(
                key,
                type,
                label,
                def,
                options,
                string.IsNullOrEmpty(description) ? null : description,
                optionLabels,
                allowAuto));
        }

        return settings;
    }

    private static IReadOnlyDictionary<string, string>? ParseOptionLabels(
        string id,
        string key,
        string type,
        JsonElement item,
        IReadOnlyList<string> options)
    {
        if (!item.TryGetProperty("optionLabels", out var labels) || labels.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (type != "select")
        {
            throw new PluginManifestException($"插件 {id} 的设置项 {key} 不是 select，不能声明 optionLabels。");
        }

        if (labels.ValueKind != JsonValueKind.Object)
        {
            throw new PluginManifestException($"插件 {id} 的设置项 {key} 的 optionLabels 必须是对象。");
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in labels.EnumerateObject())
        {
            if (!options.Contains(property.Name, StringComparer.Ordinal))
            {
                throw new PluginManifestException(
                    $"插件 {id} 的设置项 {key} 的 optionLabels 含未知选项：{property.Name}（必须是 options 里的值）。");
            }

            if (property.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(property.Value.GetString()))
            {
                throw new PluginManifestException(
                    $"插件 {id} 的设置项 {key} 的 optionLabels.{property.Name} 必须是非空字符串。");
            }

            var label = property.Value.GetString()!.Trim();
            if (label.Length > PluginStandard.MaxOptionLabelLength)
            {
                throw new PluginManifestException(
                    $"插件 {id} 的设置项 {key} 的 optionLabels.{property.Name} 过长（≤{PluginStandard.MaxOptionLabelLength} 字）。");
            }

            result[property.Name] = label;
        }

        return result.Count == 0 ? null : result;
    }

    private static bool ParseAllowAuto(string id, string key, string type, JsonElement item)
    {
        if (!item.TryGetProperty("allowAuto", out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return false;
        }

        if (type != "places")
        {
            throw new PluginManifestException($"插件 {id} 的设置项 {key} 不是 places，不能声明 allowAuto。");
        }

        if (el.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new PluginManifestException($"插件 {id} 的设置项 {key} 的 allowAuto 必须是 true/false。");
        }

        return el.GetBoolean();
    }

    /// <summary>按声明类型校验并归一化 default（保证宿主设置界面与插件拿到的值类型一致）。</summary>
    private static JsonElement NormalizeSettingDefault(
        string id,
        string key,
        string type,
        JsonElement item,
        IReadOnlyList<string> options,
        bool allowAuto)
    {
        var hasDefault = item.TryGetProperty("default", out var raw) && raw.ValueKind != JsonValueKind.Null;

        switch (type)
        {
            case "boolean":
                if (!hasDefault)
                {
                    return JsonSerializer.SerializeToElement(false);
                }

                if (raw.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    throw new PluginManifestException($"插件 {id} 的设置项 {key} 是 boolean，default 必须是 true/false。");
                }

                return raw.Clone();

            case "number":
                if (!hasDefault)
                {
                    return JsonSerializer.SerializeToElement(0);
                }

                if (raw.ValueKind != JsonValueKind.Number)
                {
                    throw new PluginManifestException($"插件 {id} 的设置项 {key} 是 number，default 必须是数字。");
                }

                return raw.Clone();

            case "select":
                if (!hasDefault)
                {
                    return JsonSerializer.SerializeToElement(options[0]);
                }

                if (raw.ValueKind != JsonValueKind.String
                    || !options.Contains(raw.GetString() ?? string.Empty, StringComparer.Ordinal))
                {
                    throw new PluginManifestException(
                        $"插件 {id} 的设置项 {key} 是 select，default 必须在 options 里：{string.Join(" / ", options)}。");
                }

                return raw.Clone();

            case "places":
                if (!hasDefault)
                {
                    return JsonSerializer.SerializeToElement(Array.Empty<object>());
                }

                return NormalizePlacesDefault(id, key, raw, allowAuto);

            default:
                if (!hasDefault)
                {
                    return JsonSerializer.SerializeToElement(string.Empty);
                }

                if (raw.ValueKind != JsonValueKind.String)
                {
                    throw new PluginManifestException($"插件 {id} 的设置项 {key} 是 string，default 必须是字符串。");
                }

                return raw.Clone();
        }
    }

    private static JsonElement NormalizePlacesDefault(string id, string key, JsonElement raw, bool allowAuto)
    {
        if (raw.ValueKind != JsonValueKind.Array)
        {
            throw new PluginManifestException($"插件 {id} 的设置项 {key} 是 places，default 必须是地点条目数组。");
        }

        var count = raw.GetArrayLength();
        if (count < 1 || count > PluginStandard.MaxPlaceItems)
        {
            throw new PluginManifestException(
                $"插件 {id} 的设置项 {key} 的 default 必须有 1..{PluginStandard.MaxPlaceItems} 个地点。");
        }

        var entries = new List<Dictionary<string, object?>>();
        var sawAuto = false;
        foreach (var entry in raw.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                throw new PluginManifestException($"插件 {id} 的设置项 {key} 的 default 里每个地点条目都必须是对象。");
            }

            var kind = OptionalString(entry, "kind")?.Trim();
            if (kind == "auto")
            {
                if (!allowAuto)
                {
                    throw new PluginManifestException(
                        $"插件 {id} 的设置项 {key} 使用了自动定位条目，但没有声明 allowAuto: true。");
                }

                if (sawAuto)
                {
                    throw new PluginManifestException($"插件 {id} 的设置项 {key} 的 default 最多只能有一个自动定位条目。");
                }

                sawAuto = true;
                entries.Add(new Dictionary<string, object?> { ["kind"] = "auto" });
                continue;
            }

            if (kind != "place")
            {
                throw new PluginManifestException(
                    $"插件 {id} 的设置项 {key} 的地点条目 kind 必须是 auto 或 place。");
            }

            var name = OptionalString(entry, "name")?.Trim() ?? string.Empty;
            if (name.Length == 0 || name.Length > PluginStandard.MaxPlaceNameLength)
            {
                throw new PluginManifestException(
                    $"插件 {id} 的设置项 {key} 的地名 name 必须是 1..{PluginStandard.MaxPlaceNameLength} 字。");
            }

            var region = OptionalString(entry, "region")?.Trim() ?? string.Empty;
            if (region.Length > PluginStandard.MaxPlaceRegionLength)
            {
                throw new PluginManifestException(
                    $"插件 {id} 的设置项 {key} 的地区 region 过长（≤{PluginStandard.MaxPlaceRegionLength} 字）。");
            }

            var lat = ReadPlaceCoordinate(id, key, entry, "lat", -90, 90);
            var lon = ReadPlaceCoordinate(id, key, entry, "lon", -180, 180);
            var normalized = new Dictionary<string, object?>
            {
                ["kind"] = "place",
                ["name"] = name,
                ["lat"] = lat,
                ["lon"] = lon,
            };
            if (region.Length > 0)
            {
                normalized["region"] = region;
            }

            entries.Add(normalized);
        }

        return JsonSerializer.SerializeToElement(entries);
    }

    private static double ReadPlaceCoordinate(string id, string key, JsonElement entry, string field, double min, double max)
    {
        if (!entry.TryGetProperty(field, out var el) || el.ValueKind != JsonValueKind.Number
            || !el.TryGetDouble(out var value) || double.IsNaN(value) || double.IsInfinity(value)
            || value < min || value > max)
        {
            throw new PluginManifestException(
                $"插件 {id} 的设置项 {key} 的 {field} 必须是 {min}..{max} 的数字。");
        }

        return value;
    }

    private static IReadOnlyList<PluginSecret> ParseSecrets(string id, JsonElement root)
    {
        var secrets = new List<PluginSecret>();
        if (!root.TryGetProperty("secrets", out var secretsEl) || secretsEl.ValueKind == JsonValueKind.Null)
        {
            return secrets;
        }

        if (secretsEl.ValueKind != JsonValueKind.Array)
        {
            throw new PluginManifestException($"插件 {id} 的 secrets 必须是数组。");
        }

        // 旧解析器把 urlPrefixes 读到了根对象上（bug）；这里兼容根对象上的遗留写法：
        // 密钥项自己声明的优先，没有时才用根级的。
        var rootPrefixes = ReadUrlPrefixes(id, root, "urlPrefixes", "根级");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in secretsEl.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new PluginManifestException($"插件 {id} 的 secrets 里每一项都必须是对象。");
            }

            var key = OptionalString(item, "key")?.Trim();
            if (string.IsNullOrEmpty(key) || !PluginStandard.IsValidSettingKey(key))
            {
                throw new PluginManifestException($"插件 {id} 有一个密钥项的 key 非法：{key ?? "(缺失)"}。");
            }

            if (!seen.Add(key))
            {
                throw new PluginManifestException($"插件 {id} 的密钥项 key 重复：{key}。");
            }

            var label = OptionalString(item, "label")?.Trim();
            if (string.IsNullOrEmpty(label))
            {
                label = key;
            }

            var consoleLinks = new List<PluginConsoleLink>();
            var consoleUrl = OptionalString(item, "consoleUrl");
            if (!string.IsNullOrWhiteSpace(consoleUrl))
            {
                RequireHttpsUrl(id, $"secrets.{key}.consoleUrl", consoleUrl!);
                consoleLinks.Add(new PluginConsoleLink("打开控制台", consoleUrl!.Trim()));
            }

            if (item.TryGetProperty("consoleUrls", out var cul) && cul.ValueKind == JsonValueKind.Array)
            {
                foreach (var link in cul.EnumerateArray())
                {
                    if (link.ValueKind != JsonValueKind.Object)
                    {
                        throw new PluginManifestException($"插件 {id} 的 secrets.{key}.consoleUrls 每一项都必须是对象。");
                    }

                    var url = OptionalString(link, "url");
                    if (string.IsNullOrWhiteSpace(url))
                    {
                        continue;
                    }

                    RequireHttpsUrl(id, $"secrets.{key}.consoleUrls", url!);
                    var linkLabel = OptionalString(link, "label");
                    consoleLinks.Add(new PluginConsoleLink(
                        string.IsNullOrWhiteSpace(linkLabel) ? "打开控制台" : linkLabel!,
                        url!.Trim()));
                }
            }

            var probeUrl = OptionalString(item, "probeUrl");
            if (!string.IsNullOrWhiteSpace(probeUrl))
            {
                RequireHttpsUrl(id, $"secrets.{key}.probeUrl", probeUrl!);
            }

            var authHeader = OptionalString(item, "authHeader")?.Trim();
            if (!string.IsNullOrEmpty(authHeader)
                && (authHeader!.Length > 64 || !authHeader.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-')))
            {
                throw new PluginManifestException(
                    $"插件 {id} 的 secrets.{key}.authHeader 只能是字母 / 数字 / 连字符，且 ≤64 字符。");
            }

            var authPrefix = OptionalString(item, "authPrefix");
            if (authPrefix is not null
                && (authPrefix.Length > 32 || authPrefix.Contains('\r') || authPrefix.Contains('\n')))
            {
                throw new PluginManifestException(
                    $"插件 {id} 的 secrets.{key}.authPrefix 不能含换行且 ≤32 字符。");
            }

            var hosts = new List<string>();
            if (item.TryGetProperty("hosts", out var hostsEl) && hostsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var hostEl in hostsEl.EnumerateArray())
                {
                    var host = hostEl.ValueKind == JsonValueKind.String ? (hostEl.GetString() ?? string.Empty).Trim() : string.Empty;
                    if (!PluginStandard.IsValidHost(host))
                    {
                        throw new PluginManifestException($"插件 {id} 的 secrets.{key}.hosts 里有非法域名：{host}。");
                    }

                    hosts.Add(host.ToLowerInvariant());
                }
            }

            var itemPrefixes = ReadUrlPrefixes(id, item, "urlPrefixes", $"secrets.{key}.urlPrefixes");
            var prefixes = itemPrefixes.Count > 0 ? itemPrefixes : rootPrefixes;

            if (hosts.Count == 0)
            {
                // 没有域名白名单的密钥声明等于「Key 可以被发到任何地方」——直接视为非法。
                throw new PluginManifestException($"插件 {id} 的密钥 {key} 缺少 hosts 域名白名单。");
            }

            foreach (var prefix in prefixes)
            {
                if (!Uri.TryCreate(prefix, UriKind.Absolute, out var prefixUri)
                    || prefixUri.Scheme != Uri.UriSchemeHttps)
                {
                    throw new PluginManifestException($"插件 {id} 的密钥 {key} 的 urlPrefixes 必须是 https 前缀：{prefix}。");
                }

                if (!hosts.Contains(prefixUri.Host.ToLowerInvariant()))
                {
                    throw new PluginManifestException(
                        $"插件 {id} 的密钥 {key} 的 urlPrefixes 必须落在 hosts 白名单里：{prefix}。");
                }
            }

            var description = OptionalString(item, "description")?.Trim();
            if (description is { Length: > PluginStandard.MaxSecretDescriptionLength })
            {
                throw new PluginManifestException(
                    $"插件 {id} 的 secrets.{key}.description 过长（≤{PluginStandard.MaxSecretDescriptionLength} 字）。");
            }

            secrets.Add(new PluginSecret(
                key,
                label,
                consoleLinks,
                string.IsNullOrWhiteSpace(probeUrl) ? null : probeUrl!.Trim(),
                hosts,
                prefixes.Count == 0 ? null : prefixes,
                string.IsNullOrWhiteSpace(authHeader) ? null : authHeader,
                authPrefix,
                string.IsNullOrEmpty(description) ? null : description));
        }

        return secrets;
    }

    private static IReadOnlyList<string> ReadUrlPrefixes(string id, JsonElement container, string property, string where)
    {
        var result = new List<string>();
        if (!container.TryGetProperty(property, out var el) || el.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var p in el.EnumerateArray())
        {
            if (p.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(p.GetString()))
            {
                throw new PluginManifestException($"插件 {id} 的 {where} 只能包含非空字符串。");
            }

            result.Add(p.GetString()!.Trim());
        }

        return result;
    }

    private static void RequireHttpsUrl(string id, string field, string url)
    {
        if (!PluginStandard.IsValidHttpUrl(url, httpsOnly: true))
        {
            throw new PluginManifestException($"插件 {id} 的 {field} 必须是 https 绝对地址：{url}。");
        }
    }

    private static string? OptionalString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? ParseDescription(string id, JsonElement root)
    {
        var description = OptionalString(root, "description")?.Trim();
        if (description is { Length: > PluginStandard.MaxDescriptionLength })
        {
            throw new PluginManifestException(
                $"插件 {id} 的 description 过长（≤{PluginStandard.MaxDescriptionLength} 字）。");
        }

        return string.IsNullOrEmpty(description) ? null : description;
    }

    private static string? ParseIcon(JsonElement root)
        => string.IsNullOrWhiteSpace(OptionalString(root, "icon")) ? null : OptionalString(root, "icon")!.Trim();

    private static string? ParseIconGlyph(string id, JsonElement root)
    {
        var hex = OptionalString(root, "iconGlyph")?.Trim();
        if (string.IsNullOrEmpty(hex))
        {
            return null;
        }

        if (GlyphFromHex(hex) is null)
        {
            throw new PluginManifestException($"插件 {id} 的 iconGlyph 必须是四位十六进制码位（如 E787）：{hex}。");
        }

        return hex.StartsWith("U+", StringComparison.OrdinalIgnoreCase) ? hex[2..] : hex;
    }

    private static string? ParseAuthor(string id, JsonElement root)
    {
        var author = OptionalString(root, "author")?.Trim();
        if (author is { Length: > PluginStandard.MaxAuthorLength })
        {
            throw new PluginManifestException($"插件 {id} 的 author 过长（≤{PluginStandard.MaxAuthorLength} 字）。");
        }

        return string.IsNullOrEmpty(author) ? null : author;
    }

    private static string? ParseHomepage(string id, JsonElement root)
    {
        var homepage = OptionalString(root, "homepage")?.Trim();
        if (string.IsNullOrEmpty(homepage))
        {
            return null;
        }

        RequireHttpsUrl(id, "homepage", homepage);
        return homepage;
    }

    private static string? ParseLicense(string id, JsonElement root)
    {
        var license = OptionalString(root, "license")?.Trim();
        if (string.IsNullOrEmpty(license))
        {
            return null;
        }

        if (!PluginStandard.IsValidLicense(license))
        {
            throw new PluginManifestException($"插件 {id} 的 license 格式非法：{license}（如 MIT / Apache-2.0）。");
        }

        return license;
    }

    private static string? ParseCategory(string id, JsonElement root)
    {
        var category = OptionalString(root, "category")?.Trim();
        if (string.IsNullOrEmpty(category))
        {
            return null;
        }

        if (!PluginStandard.IsSupportedCategory(category))
        {
            throw new PluginManifestException(
                $"插件 {id} 的 category 不受支持：{category}（支持：{string.Join(" / ", PluginStandard.SupportedCategories)}）。");
        }

        return category.ToLowerInvariant();
    }

    private static IReadOnlyList<string> ParseTags(string id, JsonElement root)
    {
        var tags = new List<string>();
        if (!root.TryGetProperty("tags", out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return tags;
        }

        if (el.ValueKind != JsonValueKind.Array)
        {
            throw new PluginManifestException($"插件 {id} 的 tags 必须是字符串数组。");
        }

        foreach (var tag in el.EnumerateArray())
        {
            var text = tag.ValueKind == JsonValueKind.String ? (tag.GetString() ?? string.Empty).Trim() : string.Empty;
            if (text.Length == 0 || text.Length > PluginStandard.MaxTagLength)
            {
                throw new PluginManifestException(
                    $"插件 {id} 的 tags 每项必须是 1..{PluginStandard.MaxTagLength} 字的字符串。");
            }

            if (!tags.Contains(text, StringComparer.Ordinal))
            {
                tags.Add(text);
            }
        }

        if (tags.Count > PluginStandard.MaxTags)
        {
            throw new PluginManifestException($"插件 {id} 的 tags 最多 {PluginStandard.MaxTags} 个。");
        }

        return tags;
    }

    private static string? ParseMinAppVersion(string id, JsonElement root)
    {
        var text = OptionalString(root, "minAppVersion")?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (!PluginStandard.IsStrictSemVer(text) || !SemanticVersion.TryParse(text, out var parsed))
        {
            throw new PluginManifestException($"插件 {id} 的 minAppVersion 不是合法的语义化版本：{text}。");
        }

        return parsed.ToString();
    }

    private static string? ParseScreenshot(string id, JsonElement root)
    {
        var text = OptionalString(root, "screenshot")?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (!PluginStandard.IsSafeRelativePath(text))
        {
            throw new PluginManifestException($"插件 {id} 的 screenshot 路径非法：{text}（必须是插件根内的相对路径）。");
        }

        var extension = Path.GetExtension(text);
        if (!PluginStandard.ScreenshotExtensions.Contains(extension))
        {
            throw new PluginManifestException(
                $"插件 {id} 的 screenshot 扩展名不支持：{extension}（只允许 .png / .jpg / .jpeg / .webp）。");
        }

        return text;
    }

    /// <summary>
    /// 解析 manifest 的 <c>theme.providers</c>（provider id → 品牌主题）。
    /// 颜色格式不对的条目直接丢掉（回落到默认色），不让整个插件拒载。
    /// </summary>
    private static IReadOnlyDictionary<string, TrayProviderTheme>? ParseTheme(JsonElement root)
    {
        if (!root.TryGetProperty("theme", out var themeEl) || themeEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!themeEl.TryGetProperty("providers", out var providersEl) || providersEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var result = new Dictionary<string, TrayProviderTheme>(StringComparer.OrdinalIgnoreCase);

        foreach (var provider in providersEl.EnumerateObject())
        {
            if (provider.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var accent = provider.Value.TryGetProperty("accent", out var accentEl) && accentEl.ValueKind == JsonValueKind.String
                ? accentEl.GetString()
                : null;

            if (!TrayProviderTheme.IsValidHex(accent))
            {
                continue;
            }

            var name = provider.Value.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                ? nameEl.GetString()
                : null;

            var accentTo = provider.Value.TryGetProperty("accentTo", out var accentToEl) && accentToEl.ValueKind == JsonValueKind.String
                ? accentToEl.GetString()
                : null;

            if (!TrayProviderTheme.IsValidHex(accentTo))
            {
                accentTo = null;
            }

            result[provider.Name] = new TrayProviderTheme(
                string.IsNullOrWhiteSpace(name) ? provider.Name : name!,
                accent!.Trim().ToUpperInvariant(),
                accentTo?.Trim().ToUpperInvariant());
        }

        return result.Count == 0 ? null : result;
    }

    private static string RequiredString(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
        {
            var text = v.GetString();
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }

            throw new PluginManifestException($"manifest 字段 {name} 为空。");
        }

        throw new PluginManifestException($"manifest 缺少必填字段：{name}");
    }
}
