using System.Text.Json;

namespace ScreenMate.Plugins;

/// <summary>manifest 中声明的单个设置项。</summary>
public sealed record PluginSetting(
    string Key,
    string Type,
    string Label,
    JsonElement Default,
    IReadOnlyList<string> Options)
{
    public bool IsBoolean => string.Equals(Type, "boolean", StringComparison.OrdinalIgnoreCase);

    public bool IsNumber => string.Equals(Type, "number", StringComparison.OrdinalIgnoreCase);

    public bool IsSelect => string.Equals(Type, "select", StringComparison.OrdinalIgnoreCase);
}

/// <summary>插件 manifest.json 的强类型视图（契约见 docs/design/02-plugin-api-v1.md）。</summary>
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
    IReadOnlyList<PluginSetting> Settings);
public sealed class PluginManifestException(string message) : Exception(message);

public static class PluginManifestParser
{
    public const int SupportedApiVersion = 1;

    public static PluginManifest Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var id = RequiredString(root, "id");
        var name = RequiredString(root, "name");
        var version = RequiredString(root, "version");
        var entry = RequiredString(root, "entry");

        if (!root.TryGetProperty("apiVersion", out var av) || av.ValueKind != JsonValueKind.Number)
        {
            throw new PluginManifestException($"插件 {id} 的 manifest 缺少 apiVersion，已拒载。");
        }

        var apiVersion = av.GetInt32();
        if (apiVersion != SupportedApiVersion)
        {
            throw new PluginManifestException($"插件 {id} 的 apiVersion={apiVersion}，宿主支持 {SupportedApiVersion}，已拒载。");
        }

        var width = 1;
        var height = 1;
        if (root.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Object)
        {
            if (size.TryGetProperty("w", out var w) && w.ValueKind == JsonValueKind.Number)
            {
                width = w.GetInt32();
            }

            if (size.TryGetProperty("h", out var h) && h.ValueKind == JsonValueKind.Number)
            {
                height = h.GetInt32();
            }
        }

        var permissions = new List<string>();
        if (root.TryGetProperty("permissions", out var perms) && perms.ValueKind == JsonValueKind.Array)
        {
            permissions.AddRange(perms.EnumerateArray().Select(p => p.GetString() ?? string.Empty));
        }

        var settings = new List<PluginSetting>();
        if (root.TryGetProperty("settings", out var settingsEl) && settingsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in settingsEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var key = item.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String
                    ? k.GetString()!
                    : null;
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }

                var type = item.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String
                    ? t.GetString()!
                    : "string";
                var label = item.TryGetProperty("label", out var l) && l.ValueKind == JsonValueKind.String
                    ? l.GetString()!
                    : key;
                var def = item.TryGetProperty("default", out var d) ? d.Clone() : default;

                var options = new List<string>();
                if (item.TryGetProperty("options", out var opts) && opts.ValueKind == JsonValueKind.Array)
                {
                    options.AddRange(opts.EnumerateArray().Select(o => o.GetString() ?? string.Empty));
                }

                settings.Add(new PluginSetting(key, type, label, def, options));
            }
        }

        var style = root.TryGetProperty("style", out var st) && st.ValueKind == JsonValueKind.String
            ? st.GetString()
            : null;

        return new PluginManifest(id, name, version, apiVersion, entry, style, width, height, permissions, settings);
    }

    private static string RequiredString(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
        {
            return v.GetString() ?? throw new PluginManifestException($"manifest 字段 {name} 为空。");
        }

        throw new PluginManifestException($"manifest 缺少必填字段：{name}");
    }
}
