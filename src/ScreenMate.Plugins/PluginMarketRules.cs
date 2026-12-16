using ScreenMate.Core.Update;

namespace ScreenMate.Plugins;

/// <summary>市场列表里某个插件当前能不能装（docs/research/11-plugin-market.md §三）。</summary>
public enum MarketAvailability
{
    /// <summary>可安装 / 可更新。</summary>
    Available,

    /// <summary>插件的 minAppVersion 高于当前应用版本 → 只显示提示，不给装。</summary>
    RequiresNewerApp,
}

/// <summary>市场列表的一行（过滤后的可展示项）。</summary>
public sealed record MarketPluginOption(MarketPlugin Plugin, MarketAvailability Availability, string? Note = null);

/// <summary>
/// 市场过滤与版本比较的纯规则（可单测）。
///
/// <para>过滤顺序：内置保留 id → 隐藏；blocklist 命中 → 隐藏；apiVersion ≠ 1 → 隐藏；
/// minAppVersion 高于当前应用 → 标记 <see cref="MarketAvailability.RequiresNewerApp"/>（不静默装）。</para>
/// </summary>
public static class PluginMarketRules
{
    /// <summary>把索引条目过滤成可展示的市场列表（保持索引顺序）。</summary>
    /// <param name="plugins">索引里的条目。</param>
    /// <param name="blocklist">下架名单。</param>
    /// <param name="hostVersion">当前应用版本（semver 字符串）。</param>
    /// <param name="reservedIds">内置保留 id（不从市场展示 / 更新）。</param>
    /// <param name="rejected">被拒收条目说明（追加进去，调用方记日志）。</param>
    public static IReadOnlyList<MarketPluginOption> BuildOptions(
        IReadOnlyList<MarketPlugin> plugins,
        PluginBlocklist blocklist,
        string? hostVersion,
        IEnumerable<string>? reservedIds,
        ICollection<string>? rejected = null)
    {
        var reserved = new HashSet<string>(reservedIds ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var options = new List<MarketPluginOption>();

        foreach (var plugin in plugins)
        {
            if (reserved.Contains(plugin.Id))
            {
                rejected?.Add($"{plugin.Id}：内置插件保留 id，不从市场提供");
                continue;
            }

            if (blocklist.IsBlocked(plugin.Id, plugin.Version))
            {
                continue;
            }

            if (plugin.ApiVersion != PluginStandard.SupportedApiVersion)
            {
                rejected?.Add($"{plugin.Id}：apiVersion={plugin.ApiVersion}，当前只支持 {PluginStandard.SupportedApiVersion}");
                continue;
            }

            if (RequiresNewerApp(plugin.MinAppVersion, hostVersion))
            {
                options.Add(new MarketPluginOption(
                    plugin,
                    MarketAvailability.RequiresNewerApp,
                    $"需要 ScreenMate {plugin.MinAppVersion} 或更高"));
                continue;
            }

            options.Add(new MarketPluginOption(plugin, MarketAvailability.Available));
        }

        return options;
    }

    /// <summary>
    /// 市场版本是否比已安装版本新（严格 semver；带 <c>-pre</c> 的预发布不提供更新；
    /// 两边相同 / 市场更旧 / 版本号解析失败 → false）。
    /// </summary>
    public static bool IsNewerVersion(string? candidate, string? installed)
    {
        if (!PluginStandard.IsStrictSemVer(candidate) || !SemanticVersion.TryParse(candidate, out var market))
        {
            return false;
        }

        // 预发布版本不上市场 → 也不触发更新（docs/research/11 §五「忽略 -pre 预发布」）。
        if (market.IsPrerelease)
        {
            return false;
        }

        if (!PluginStandard.IsStrictSemVer(installed) || !SemanticVersion.TryParse(installed, out var current))
        {
            return false;
        }

        return market > current;
    }

    /// <summary>把插件条目转成「当前版本」的 release 记录。</summary>
    public static MarketPluginRelease ToRelease(MarketPlugin plugin)
        => new(plugin.Version, plugin.Url, plugin.Sha256, plugin.SizeBytes, plugin.PublishedAt, plugin.MinAppVersion);

    /// <summary>
    /// 全部可安装版本（当前 + 历史；按版本号从新到旧，供历史版本 / 重装入口用）。
    /// 同版本号去重（当前版本优先）。
    /// </summary>
    public static IReadOnlyList<MarketPluginRelease> AvailableVersions(MarketPlugin plugin)
    {
        var releases = new List<MarketPluginRelease> { ToRelease(plugin) };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { plugin.Version };
        foreach (var release in plugin.HistoryOrEmpty)
        {
            if (seen.Add(release.Version))
            {
                releases.Add(release);
            }
        }

        releases.Sort((a, b) =>
        {
            var left = SemanticVersion.TryParse(a.Version, out var leftParsed) ? leftParsed : null;
            var right = SemanticVersion.TryParse(b.Version, out var rightParsed) ? rightParsed : null;
            if (left is null && right is null)
            {
                return string.CompareOrdinal(b.Version, a.Version);
            }

            if (left is null)
            {
                return 1;
            }

            if (right is null)
            {
                return -1;
            }

            return right.CompareTo(left);
        });

        return releases;
    }

    /// <summary>按版本号在插件条目里找 release（当前版本或历史版本）；找不到返回 null。</summary>
    public static MarketPluginRelease? FindRelease(MarketPlugin plugin, string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        return AvailableVersions(plugin)
            .FirstOrDefault(r => string.Equals(r.Version, version.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary><c>minAppVersion</c> 是否高于当前应用版本（要求更新应用）。</summary>
    public static bool RequiresNewerApp(string? minAppVersion, string? hostVersion)
    {
        if (string.IsNullOrWhiteSpace(minAppVersion) || string.IsNullOrWhiteSpace(hostVersion))
        {
            return false;
        }

        if (!SemanticVersion.TryParse(minAppVersion, out var required)
            || !SemanticVersion.TryParse(hostVersion, out var host))
        {
            return false;
        }

        return host < required;
    }

    /// <summary>权限的人话说明（安装确认框里给用户看；未知权限原样返回）。</summary>
    public static string PermissionLabel(string permission) => permission.ToLowerInvariant() switch
    {
        "time" => "读取当前时间",
        "system-stats" => "读取系统状态（CPU / 内存 / 显卡等）",
        "net" => "联网获取数据",
        "tray" => "往托盘提示里显示内容",
        _ => permission,
    };

    /// <summary>把权限列表拼成一句人话（空列表 = 不需要特殊权限）。</summary>
    public static string PermissionSummary(IReadOnlyList<string>? permissions)
    {
        if (permissions is null || permissions.Count == 0)
        {
            return "不需要特殊权限";
        }

        return string.Join("；", permissions.Select(PermissionLabel).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>市场列表搜索 / 分类筛选（空搜索 + 空分类 = 全部；保持索引顺序）。</summary>
    public static IReadOnlyList<MarketPluginOption> FilterOptions(
        IEnumerable<MarketPluginOption> options,
        string? query,
        string? category)
    {
        var keyword = query?.Trim() ?? string.Empty;
        var wantedCategory = category?.Trim() ?? string.Empty;

        return options
            .Where(option => MatchesCategory(option.Plugin, wantedCategory))
            .Where(option => keyword.Length == 0 || MatchesQuery(option.Plugin, keyword))
            .ToList();
    }

    private static bool MatchesCategory(MarketPlugin plugin, string category)
        => category.Length == 0 || string.Equals(plugin.Category ?? "other", category, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesQuery(MarketPlugin plugin, string keyword)
    {
        if (Contains(plugin.Name, keyword) || Contains(plugin.Id, keyword) || Contains(plugin.Description, keyword)
            || Contains(plugin.Author, keyword))
        {
            return true;
        }

        return plugin.Tags.Any(tag => Contains(tag, keyword));
    }

    private static bool Contains(string? text, string keyword)
        => text is not null && text.Contains(keyword, StringComparison.OrdinalIgnoreCase);

    /// <summary>分类的人话名（未知分类原样返回）。</summary>
    public static string CategoryLabel(string? category) => (category ?? string.Empty).ToLowerInvariant() switch
    {
        "time" => "时间",
        "calendar" => "日历",
        "productivity" => "效率",
        "system" => "系统",
        "weather" => "天气",
        "finance" => "财务",
        "media" => "媒体",
        "ambient" => "氛围",
        "other" => "其它",
        "" => "其它",
        var other => other,
    };

    /// <summary>包大小的可读文本（如 <c>12.3 KB</c>）。</summary>
    public static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024.0:0.#} KB";
        }

        return $"{bytes / (1024.0 * 1024.0):0.#} MB";
    }
}

/// <summary>插件来源（已安装记录里用；决定「已安装」列表的来源徽标）。</summary>
public static class InstalledPluginSources
{
    public const string BuiltIn = "builtin";
    public const string Market = "market";
    public const string Local = "local";

    /// <summary>来源徽标文案。</summary>
    public static string Label(string? source) => source switch
    {
        Market => "市场",
        Local => "本地",
        BuiltIn => "内置",
        _ => "本地",
    };
}

/// <summary>一条已安装插件的记录（来源 / 版本 / 包哈希 / 时间），存 <c>installed-plugins.json</c>。</summary>
public sealed record InstalledPluginRecord(
    string Id,
    string Source,
    string Version,
    string? Sha256,
    DateTimeOffset InstalledAt);
