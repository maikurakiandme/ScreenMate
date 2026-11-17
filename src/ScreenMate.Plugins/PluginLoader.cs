using System.Text.Json;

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
    IReadOnlyList<PluginSetting> Schema);

/// <summary>插件来源：一个目录 + 该目录下插件的 URL 前缀。</summary>
public sealed record PluginSource(string BaseUrl, string Directory);

/// <summary>
/// 插件加载器：扫描目录 → 解析 manifest → 合并设置 → 生成注入仪表盘的描述列表。
/// 内置插件目录与用户插件目录都走这里；同 id 时后加载的（用户插件）覆盖先加载的（内置）。
/// 被禁用的插件（settings.json 的 DisabledPlugins）直接跳过。
/// </summary>
public sealed class PluginLoader
{
    private readonly PluginSettingsStore _settingsStore;
    private readonly IReadOnlySet<string> _disabledIds;
    private readonly Action<string>? _log;

    public PluginLoader(
        PluginSettingsStore settingsStore,
        IEnumerable<string>? disabledIds = null,
        Action<string>? log = null)
    {
        _settingsStore = settingsStore;
        _disabledIds = new HashSet<string>(disabledIds ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        _log = log;
    }

    public IReadOnlyList<PluginDescriptor> Load(IEnumerable<PluginSource> sources)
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
                var descriptor = TryLoad(source, dir);
                if (descriptor is null)
                {
                    continue;
                }

                result[descriptor.Id] = descriptor;
            }
        }

        return result.Values.OrderBy(d => d.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>全部可用插件（含被禁用的），供插件管理界面展示。</summary>
    public IReadOnlyList<PluginDescriptor> LoadAll(IEnumerable<PluginSource> sources)
        => new PluginLoader(_settingsStore, null, _log).Load(sources);

    private PluginDescriptor? TryLoad(PluginSource source, string dir)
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

        if (_disabledIds.Contains(manifest.Id))
        {
            _log?.Invoke($"插件 {manifest.Id} 已被禁用，跳过加载。");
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
            manifest.Settings);
    }
}
