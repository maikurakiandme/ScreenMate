using System.Text.Json;
using ScreenMate.Core.Tray;
using ScreenMate.Core.Update;

namespace ScreenMate.Plugins;

/// <summary>注入给仪表盘的插件描述（字段与前端 dashboard.js 约定一致）。</summary>
public sealed record PluginDescriptor(
    string Id,
    string Name,
    string Version,
    string BaseUrl,
    string EntryUrl,
    string? StyleUrl,
    int Width,
    int Height,
    IReadOnlyDictionary<string, JsonElement> Settings,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<PluginSetting> Schema,
    IReadOnlyList<PluginSecret> Secrets,
    bool IsBuiltIn,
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
    string? Entry = null,
    string? Style = null)
{
    /// <summary>
    /// 插件隔离主机名（R8，docs/archive/11-plugin-market.md §6.2）：iframe 文档所在源，
    /// 宿主用它的 host 反查真实 pluginId。由 id 确定性推导。
    /// </summary>
    public string Host => PluginHostNames.HostFor(Id);

    /// <summary>入口脚本相对插件根的路径（宿主生成 frame.html 用；null 时回退 index.js）。</summary>
    public string EntryRelative => Entry ?? "index.js";

    /// <summary>样式表相对插件根的路径（null = 无样式）。</summary>
    public string? StyleRelative => Style;

    /// <summary>列表里显示的标识（emoji 图标优先，否则用名字首字）。</summary>
    public string Badge => string.IsNullOrWhiteSpace(Icon)
        ? (string.IsNullOrWhiteSpace(Name) ? "?" : Name[..1])
        : Icon!;

    /// <summary>宿主 chrome 该不该用单色图标字形（有 <c>iconGlyph</c> 就用，不再混排 emoji）。</summary>
    public bool HasGlyph => !string.IsNullOrEmpty(IconGlyph);
}

/// <summary>插件来源：一个目录 + 该目录下插件的 URL 前缀。</summary>
public sealed record PluginSource(string BaseUrl, string Directory, bool IsBuiltIn = false);

/// <summary>
/// 插件加载器：扫描目录 → 解析 manifest → 合并设置 → 生成注入仪表盘的描述列表。
/// 内置插件目录与用户插件目录都走这里；同 id 时后加载的（用户插件）覆盖先加载的（内置）。
/// 被禁用的插件（settings.json 的 DisabledPlugins）直接跳过。
/// </summary>
public sealed class PluginLoader
{
    private readonly PluginSettingsStore _settingsStore;
    private readonly IReadOnlySet<string> _disabledIds;
    private readonly IReadOnlyList<string> _order;
    private readonly Action<string>? _log;
    private readonly SemanticVersion? _hostVersion;

    /// <param name="order">插件 id 的显示顺序（命中者按此排在前，未列出的按 id 字母序追加）。</param>
    /// <param name="hostVersion">
    /// 宿主应用版本（用于校验 manifest 的 <c>minAppVersion</c>；null = 不校验，测试与探针可省）。
    /// </param>
    public PluginLoader(
        PluginSettingsStore settingsStore,
        IEnumerable<string>? disabledIds = null,
        Action<string>? log = null,
        IEnumerable<string>? order = null,
        string? hostVersion = null)
    {
        _settingsStore = settingsStore;
        _disabledIds = new HashSet<string>(disabledIds ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        _order = (order ?? Array.Empty<string>()).ToList();
        _log = log;
        _hostVersion = SemanticVersion.TryParse(hostVersion, out var parsed) ? parsed : null;
    }

    public IReadOnlyList<PluginDescriptor> Load(IEnumerable<PluginSource> sources)
        => LoadCore(sources, includeDisabled: false);

    /// <summary>全部可用插件（含被禁用的），供插件管理界面展示。</summary>
    public IReadOnlyList<PluginDescriptor> LoadAll(IEnumerable<PluginSource> sources)
        => LoadCore(sources, includeDisabled: true);

    /// <summary>
    /// 扫盘加载插件。
    /// <paramref name="includeDisabled"/>=true 时连被禁用的插件一起返回（插件管理界面用）。
    /// </summary>
    private IReadOnlyList<PluginDescriptor> LoadCore(IEnumerable<PluginSource> sources, bool includeDisabled)
    {
        var result = new Dictionary<string, PluginDescriptor>(StringComparer.OrdinalIgnoreCase);

        foreach (var source in sources)
        {
            if (!Directory.Exists(source.Directory))
            {
                continue;
            }

            foreach (var dir in Directory.EnumerateDirectories(source.Directory))
            {
                var descriptor = TryLoad(source, dir, includeDisabled);
                if (descriptor is null)
                {
                    continue;
                }

                result[descriptor.Id] = descriptor;
            }
        }

        return Sort(result.Values);
    }

    /// <summary>按顺序表排序：命中顺序表的在前（表内相对顺序保留），未列出的按 id 字母序追加。</summary>
    private IReadOnlyList<PluginDescriptor> Sort(IEnumerable<PluginDescriptor> descriptors)
    {
        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        foreach (var id in _order)
        {
            if (!rank.ContainsKey(id))
            {
                rank[id] = index++;
            }
        }

        return descriptors
            .OrderBy(d => rank.TryGetValue(d.Id, out var r) ? r : int.MaxValue)
            .ThenBy(d => d.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private PluginDescriptor? TryLoad(PluginSource source, string dir, bool includeDisabled)
    {
        var manifestPath = Path.Combine(dir, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        PluginManifest manifest;
        try
        {
            manifest = PluginManifestParser.Parse(File.ReadAllText(manifestPath));
        }
        catch (Exception ex) when (ex is PluginManifestException or JsonException)
        {
            _log?.Invoke($"跳过插件 {Path.GetFileName(dir)}：{ex.Message}");
            return null;
        }

        if (!includeDisabled && _disabledIds.Contains(manifest.Id))
        {
            _log?.Invoke($"插件 {manifest.Id} 已被禁用，跳过加载。");
            return null;
        }

        // 规范：minAppVersion 声明了最低宿主版本；宿主更低时跳过并说明原因（不静默降级）。
        if (manifest.MinAppVersion is not null
            && _hostVersion is not null
            && SemanticVersion.TryParse(manifest.MinAppVersion, out var required)
            && _hostVersion < required)
        {
            _log?.Invoke(
                $"跳过插件 {manifest.Id}：需要 ScreenMate {manifest.MinAppVersion} 或更高（当前 {_hostVersion}）。");
            return null;
        }

        var settings = new Dictionary<string, JsonElement>();
        foreach (var declared in manifest.Settings)
        {
            settings[declared.Key] = declared.Default;
        }

        foreach (var (key, value) in _settingsStore.Load(manifest.Id))
        {
            settings[key] = value;
        }

        var baseUrl = source.BaseUrl.TrimEnd('/') + "/" + manifest.Id + "/";

        return new PluginDescriptor(
            manifest.Id,
            manifest.Name,
            manifest.Version,
            baseUrl,
            baseUrl + manifest.Entry,
            manifest.Style is null ? null : baseUrl + manifest.Style,
            manifest.Width,
            manifest.Height,
            settings,
            manifest.Permissions,
            manifest.Settings,
            manifest.Secrets,
            source.IsBuiltIn,
            manifest.Description,
            manifest.Icon,
            manifest.Theme,
            PluginManifestParser.GlyphFromHex(manifest.IconGlyph),
            manifest.MinWidth,
            manifest.MinHeight,
            manifest.Author,
            manifest.Homepage,
            manifest.License,
            manifest.Category,
            manifest.Tags,
            manifest.MinAppVersion,
            manifest.Entry,
            manifest.Style);
    }
}
