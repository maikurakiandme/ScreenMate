using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScreenMate.Plugins;

/// <summary>市场索引里的一个历史版本（可回滚 / 重装；docs/research/11 §五）。</summary>
public sealed record MarketPluginRelease(
    string Version,
    string Url,
    string Sha256,
    long SizeBytes,
    string? PublishedAt,
    string? MinAppVersion = null);

/// <summary>市场索引里的一个插件条目（契约见 docs/research/11-plugin-market.md §三）。</summary>
public sealed record MarketPlugin(
    string Id,
    string Name,
    string Version,
    int ApiVersion,
    string? MinAppVersion,
    string? Description,
    string? Author,
    string? License,
    string? Category,
    IReadOnlyList<string> Tags,
    string? IconGlyph,
    IReadOnlyList<string> Permissions,
    int Width,
    int Height,
    string Url,
    string Sha256,
    long SizeBytes,
    string? PublishedAt,
    string? ScreenshotUrl = null,
    IReadOnlyList<MarketPluginRelease>? History = null)
{
    /// <summary>历史版本（旧版本；为空表示没有历史版本可回滚）。</summary>
    public IReadOnlyList<MarketPluginRelease> HistoryOrEmpty => History ?? Array.Empty<MarketPluginRelease>();
}

/// <summary>市场索引文件的解析结果（坏条目逐条拒收，不连坐整个索引）。</summary>
public sealed record MarketIndexParseResult(
    string? GeneratedAt,
    IReadOnlyList<MarketPlugin> Plugins,
    IReadOnlyList<string> Rejected);

/// <summary>市场索引文件本身不合法（不是 JSON、schemaVersion 不支持、缺 plugins 数组）。</summary>
public sealed class MarketIndexException(string message) : Exception(message);

/// <summary>
/// 市场索引 <c>index.json</c> 的解析与强校验（纯逻辑，可单测）。
///
/// <para>原则：<b>单个条目不合法 → 只拒收这一条并记原因</b>，不让一个坏条目把整个市场弄空；
/// 但文件级结构不对（schemaVersion ≠ 1 / 没有 plugins 数组）视为整体无效。</para>
/// </summary>
public static class MarketIndexParser
{
    /// <summary>宿主支持的市场索引 schema 版本。</summary>
    public const int SupportedSchemaVersion = 1;

    private static readonly Regex Sha256Pattern = new("^[0-9a-fA-F]{64}$", RegexOptions.Compiled);
    private static readonly Regex GlyphPattern = new("^[0-9a-fA-F]{4}$", RegexOptions.Compiled);

    /// <summary>解析 <c>index.json</c>。</summary>
    /// <exception cref="MarketIndexException">文件级结构不合法。</exception>
    public static MarketIndexParseResult Parse(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new MarketIndexException($"市场索引不是合法的 JSON：{ex.Message}");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new MarketIndexException("市场索引必须是一个 JSON 对象。");
            }

            if (!root.TryGetProperty("schemaVersion", out var sv) || sv.ValueKind != JsonValueKind.Number
                || !sv.TryGetInt32(out var schemaVersion))
            {
                throw new MarketIndexException("市场索引缺少 schemaVersion。");
            }

            if (schemaVersion != SupportedSchemaVersion)
            {
                throw new MarketIndexException(
                    $"市场索引 schemaVersion={schemaVersion}，当前只支持 {SupportedSchemaVersion}（请更新 ScreenMate）。");
            }

            if (!root.TryGetProperty("plugins", out var pluginsElement) || pluginsElement.ValueKind != JsonValueKind.Array)
            {
                throw new MarketIndexException("市场索引缺少 plugins 数组。");
            }

            var generatedAt = OptionalString(root, "generatedAt");
            var plugins = new List<MarketPlugin>();
            var rejected = new List<string>();
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in pluginsElement.EnumerateArray())
            {
                var attempt = TryParseEntry(item);
                if (attempt.Plugin is null)
                {
                    rejected.Add(attempt.Error ?? "未知错误");
                    continue;
                }

                // 同一 id 出现多次：保留先出现的（索引生成器不该产出重复，客户端按先到先得兜底）。
                if (!seenIds.Add(attempt.Plugin.Id))
                {
                    rejected.Add($"{attempt.Plugin.Id}：索引里重复出现，已忽略后面的条目");
                    continue;
                }

                plugins.Add(attempt.Plugin);
            }

            return new MarketIndexParseResult(generatedAt, plugins, rejected);
        }
    }

    private static (MarketPlugin? Plugin, string? Error) TryParseEntry(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            return (null, "条目不是 JSON 对象");
        }

        var id = OptionalString(item, "id")?.Trim() ?? string.Empty;
        var label = string.IsNullOrEmpty(id) ? "(无 id)" : id;

        if (!PluginStandard.IsValidId(id))
        {
            return (null, $"{label}：id 非法");
        }

        try
        {
            var name = RequiredString(item, "name").Trim();
            if (name.Length == 0 || name.Length > PluginStandard.MaxNameLength)
            {
                return (null, $"{label}：name 缺失或过长");
            }

            var version = RequiredString(item, "version").Trim();
            if (!PluginStandard.IsStrictSemVer(version) || !Core.Update.SemanticVersion.TryParse(version, out _))
            {
                return (null, $"{label}：version 不是合法语义化版本（{version}）");
            }

            var apiVersion = RequiredInt(item, "apiVersion");

            var minAppVersion = OptionalString(item, "minAppVersion")?.Trim();
            if (!string.IsNullOrEmpty(minAppVersion)
                && (!PluginStandard.IsStrictSemVer(minAppVersion) || !Core.Update.SemanticVersion.TryParse(minAppVersion, out _)))
            {
                return (null, $"{label}：minAppVersion 不是合法语义化版本（{minAppVersion}）");
            }

            var description = OptionalString(item, "description")?.Trim();
            if (description is not null && description.Length > PluginStandard.MaxDescriptionLength)
            {
                return (null, $"{label}：description 过长");
            }

            var author = OptionalString(item, "author")?.Trim();
            if (author is not null && author.Length > PluginStandard.MaxAuthorLength)
            {
                return (null, $"{label}：author 过长");
            }

            var license = OptionalString(item, "license")?.Trim();
            if (!string.IsNullOrEmpty(license) && !PluginStandard.IsValidLicense(license))
            {
                return (null, $"{label}：license 非法（{license}）");
            }

            var category = OptionalString(item, "category")?.Trim();
            if (!string.IsNullOrEmpty(category) && !PluginStandard.IsSupportedCategory(category))
            {
                return (null, $"{label}：category 不在白名单内（{category}）");
            }

            var tags = ParseStringArray(item, "tags");
            if (tags.Count > PluginStandard.MaxTags)
            {
                return (null, $"{label}：tags 超过 {PluginStandard.MaxTags} 个");
            }

            if (tags.Any(tag => tag.Length == 0 || tag.Length > PluginStandard.MaxTagLength))
            {
                return (null, $"{label}：tags 里有空标签或过长标签");
            }

            var iconGlyph = OptionalString(item, "iconGlyph")?.Trim();
            if (!string.IsNullOrEmpty(iconGlyph) && !GlyphPattern.IsMatch(iconGlyph))
            {
                return (null, $"{label}：iconGlyph 必须是 4 位十六进制码位");
            }

            var permissions = ParseStringArray(item, "permissions");
            if (permissions.Any(p => !PluginStandard.IsSupportedPermission(p)))
            {
                return (null, $"{label}：permissions 里有不在白名单内的能力");
            }

            var width = 1;
            var height = 1;
            if (item.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Object)
            {
                if (size.TryGetProperty("w", out var w))
                {
                    if (w.ValueKind != JsonValueKind.Number || !w.TryGetInt32(out width)
                        || width < 1 || width > PluginStandard.MaxGridSpan)
                    {
                        return (null, $"{label}：size.w 非法");
                    }
                }

                if (size.TryGetProperty("h", out var h))
                {
                    if (h.ValueKind != JsonValueKind.Number || !h.TryGetInt32(out height)
                        || height < 1 || height > PluginStandard.MaxGridSpan)
                    {
                        return (null, $"{label}：size.h 非法");
                    }
                }
            }

            var url = RequiredString(item, "url").Trim();
            if (!PluginStandard.IsValidHttpUrl(url, httpsOnly: true))
            {
                return (null, $"{label}：url 必须是 https 地址");
            }

            var sha256 = RequiredString(item, "sha256").Trim();
            if (!Sha256Pattern.IsMatch(sha256))
            {
                return (null, $"{label}：sha256 必须是 64 位十六进制");
            }

            var sizeBytes = RequiredLong(item, "sizeBytes");
            if (sizeBytes <= 0 || sizeBytes > PluginInstaller.MaxTotalBytes)
            {
                return (null, $"{label}：sizeBytes 超出范围");
            }

            var publishedAt = OptionalString(item, "publishedAt")?.Trim();

            var screenshotUrl = OptionalString(item, "screenshotUrl")?.Trim();
            if (!string.IsNullOrEmpty(screenshotUrl) && !PluginStandard.IsValidHttpUrl(screenshotUrl, httpsOnly: true))
            {
                return (null, $"{label}：screenshotUrl 必须是 https 地址");
            }

            var history = ParseHistory(item, id, version);

            return (new MarketPlugin(
                id,
                name,
                version,
                apiVersion,
                string.IsNullOrEmpty(minAppVersion) ? null : minAppVersion,
                description,
                author,
                string.IsNullOrEmpty(license) ? null : license,
                string.IsNullOrEmpty(category) ? null : category.ToLowerInvariant(),
                tags.Select(t => t.ToLowerInvariant()).ToList(),
                string.IsNullOrEmpty(iconGlyph) ? null : iconGlyph.ToUpperInvariant(),
                permissions.Select(p => p.ToLowerInvariant()).ToList(),
                width,
                height,
                url,
                sha256.ToLowerInvariant(),
                sizeBytes,
                string.IsNullOrEmpty(publishedAt) ? null : publishedAt,
                string.IsNullOrEmpty(screenshotUrl) ? null : screenshotUrl,
                history), null);
        }
        catch (MarketIndexException ex)
        {
            return (null, $"{label}：{ex.Message}");
        }
    }

    /// <summary>
    /// 解析可选的 <c>history</c> 数组（旧版本列表；docs/research/11 §五回滚）。
    /// 当前版本不问 history 里出现；无效条目直接拒收整个插件条目（CI 生成的索引不应该有无效历史项）。
    /// </summary>
    private static IReadOnlyList<MarketPluginRelease> ParseHistory(JsonElement item, string id, string currentVersion)
    {
        var history = new List<MarketPluginRelease>();
        if (!item.TryGetProperty("history", out var historyEl) || historyEl.ValueKind == JsonValueKind.Null)
        {
            return history;
        }

        if (historyEl.ValueKind != JsonValueKind.Array)
        {
            throw new MarketIndexException($"插件 {id} 的 history 必须是数组");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { currentVersion };
        foreach (var entry in historyEl.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                throw new MarketIndexException($"插件 {id} 的 history 条目必须是对象");
            }

            var version = RequiredString(entry, "version").Trim();
            if (!PluginStandard.IsStrictSemVer(version) || !Core.Update.SemanticVersion.TryParse(version, out _))
            {
                throw new MarketIndexException($"插件 {id} 的 history 条目 version 非法（{version}）");
            }

            var url = RequiredString(entry, "url").Trim();
            if (!PluginStandard.IsValidHttpUrl(url, httpsOnly: true))
            {
                throw new MarketIndexException($"插件 {id} 的历史版本 {version} 的 url 必须是 https 地址");
            }

            var sha256 = RequiredString(entry, "sha256").Trim();
            if (!Sha256Pattern.IsMatch(sha256))
            {
                throw new MarketIndexException($"插件 {id} 的历史版本 {version} 的 sha256 非法");
            }

            var sizeBytes = RequiredLong(entry, "sizeBytes");
            if (sizeBytes <= 0 || sizeBytes > PluginInstaller.MaxTotalBytes)
            {
                throw new MarketIndexException($"插件 {id} 的历史版本 {version} 的 sizeBytes 超出范围");
            }

            var minAppVersion = OptionalString(entry, "minAppVersion")?.Trim();
            if (!string.IsNullOrEmpty(minAppVersion)
                && (!PluginStandard.IsStrictSemVer(minAppVersion) || !Core.Update.SemanticVersion.TryParse(minAppVersion, out _)))
            {
                throw new MarketIndexException($"插件 {id} 的历史版本 {version} 的 minAppVersion 非法");
            }

            if (!seen.Add(version))
            {
                continue;
            }

            history.Add(new MarketPluginRelease(
                version,
                url,
                sha256.ToLowerInvariant(),
                sizeBytes,
                OptionalString(entry, "publishedAt")?.Trim(),
                string.IsNullOrEmpty(minAppVersion) ? null : minAppVersion));
        }

        return history;
    }

    private static string RequiredString(JsonElement obj, string field)
    {
        if (!obj.TryGetProperty(field, out var value) || value.ValueKind != JsonValueKind.String)
        {
            throw new MarketIndexException($"缺少 {field}");
        }

        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new MarketIndexException($"{field} 不能为空");
        }

        return text;
    }

    private static int RequiredInt(JsonElement obj, string field)
    {
        if (!obj.TryGetProperty(field, out var value) || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt32(out var number))
        {
            throw new MarketIndexException($"缺少 {field} 或不是整数");
        }

        return number;
    }

    private static long RequiredLong(JsonElement obj, string field)
    {
        if (!obj.TryGetProperty(field, out var value) || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt64(out var number))
        {
            throw new MarketIndexException($"缺少 {field} 或不是整数");
        }

        return number;
    }

    private static string? OptionalString(JsonElement obj, string field)
    {
        if (!obj.TryGetProperty(field, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return value.GetString();
    }

    private static List<string> ParseStringArray(JsonElement obj, string field)
    {
        var result = new List<string>();
        if (!obj.TryGetProperty(field, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return result;
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new MarketIndexException($"{field} 必须是字符串数组");
        }

        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw new MarketIndexException($"{field} 只能包含字符串");
            }

            result.Add((item.GetString() ?? string.Empty).Trim());
        }

        return result;
    }
}

/// <summary>下架名单里的一条记录（带版本 = 只拉黑该版本；不带版本 = 该插件全部版本）。</summary>
public sealed record BlocklistEntry(string Id, string? Version, string? Reason);

/// <summary>
/// 下架名单 <c>blocklist.json</c>（纯逻辑，可单测）。命中规则见 docs/research/11-plugin-market.md §三/§五：
/// 命中的 id / id@version 在市场里隐藏，已安装的对应版本被禁用。
/// </summary>
public sealed class PluginBlocklist
{
    private readonly IReadOnlyList<BlocklistEntry> _entries;

    private PluginBlocklist(IReadOnlyList<BlocklistEntry> entries) => _entries = entries;

    /// <summary>空名单（没有拉黑任何插件）。</summary>
    public static PluginBlocklist Empty { get; } = new(Array.Empty<BlocklistEntry>());

    public IReadOnlyList<BlocklistEntry> Entries => _entries;

    /// <summary>解析下架名单。整体结构不对或条目缺 id 时抛 <see cref="MarketIndexException"/>。</summary>
    public static PluginBlocklist Parse(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new MarketIndexException($"下架名单不是合法的 JSON：{ex.Message}");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new MarketIndexException("下架名单必须是一个 JSON 对象。");
            }

            if (root.TryGetProperty("schemaVersion", out var sv)
                && (sv.ValueKind != JsonValueKind.Number || !sv.TryGetInt32(out var schema) || schema != 1))
            {
                throw new MarketIndexException("下架名单 schemaVersion 不支持（当前只支持 1）。");
            }

            if (!root.TryGetProperty("blocked", out var blocked) || blocked.ValueKind != JsonValueKind.Array)
            {
                throw new MarketIndexException("下架名单缺少 blocked 数组。");
            }

            var entries = new List<BlocklistEntry>();
            foreach (var item in blocked.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    throw new MarketIndexException("下架名单条目必须是 JSON 对象。");
                }

                var id = item.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                    ? idEl.GetString()?.Trim()
                    : null;
                if (!PluginStandard.IsValidId(id))
                {
                    throw new MarketIndexException("下架名单条目缺少合法的 id。");
                }

                var version = item.TryGetProperty("version", out var verEl) && verEl.ValueKind == JsonValueKind.String
                    ? verEl.GetString()?.Trim()
                    : null;
                var reason = item.TryGetProperty("reason", out var reasonEl) && reasonEl.ValueKind == JsonValueKind.String
                    ? reasonEl.GetString()?.Trim()
                    : null;
                entries.Add(new BlocklistEntry(id!, string.IsNullOrEmpty(version) ? null : version, reason));
            }

            return new PluginBlocklist(entries);
        }
    }

    /// <summary>某个插件的某个版本是否在名单里。</summary>
    /// <param name="pluginId">插件 id。</param>
    /// <param name="version">插件版本；null 时只要该 id 有无版本条目就算命中。</param>
    public bool IsBlocked(string? pluginId, string? version)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
        {
            return false;
        }

        foreach (var entry in _entries)
        {
            if (!string.Equals(entry.Id, pluginId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (entry.Version is null
                || (version is not null && string.Equals(entry.Version, version, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>整个插件是否被永久拉黑（无版本条目）。</summary>
    public bool IsIdBlocked(string? pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
        {
            return false;
        }

        return _entries.Any(e =>
            string.Equals(e.Id, pluginId, StringComparison.OrdinalIgnoreCase) && e.Version is null);
    }
}
