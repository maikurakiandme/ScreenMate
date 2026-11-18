using System.Text.Json;

namespace ScreenMate.Plugins;

/// <summary>
/// 插件设置存储：%APPDATA%\ScreenMate\plugin-settings\&lt;id&gt;.json（原子写入）。
/// </summary>
public sealed class PluginSettingsStore
{
    private readonly string _root;

    public PluginSettingsStore(string root)
    {
        _root = root;
    }

    public IReadOnlyDictionary<string, JsonElement> Load(string pluginId)
    {
        var path = PathFor(pluginId);
        if (!File.Exists(path))
        {
            return new Dictionary<string, JsonElement>();
        }

        try
        {
            var json = File.ReadAllText(path);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
            return parsed ?? new Dictionary<string, JsonElement>();
        }
        catch (JsonException)
        {
            // 设置损坏不让插件起不来，忽略损坏内容，用默认值兜底。
            return new Dictionary<string, JsonElement>();
        }
    }

    public void Save(string pluginId, IReadOnlyDictionary<string, JsonElement> values)
    {
        Directory.CreateDirectory(_root);
        var path = PathFor(pluginId);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(values, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>删除某个插件的设置（卸载插件时调用）。</summary>
    public void Delete(string pluginId)
    {
        var path = PathFor(pluginId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private string PathFor(string pluginId)
    {
        var safe = string.Concat(pluginId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        return Path.Combine(_root, safe + ".json");
    }
}
