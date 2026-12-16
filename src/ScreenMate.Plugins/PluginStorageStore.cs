using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScreenMate.Plugins;

/// <summary>
/// 插件的**私有键值存储**：<c>%APPDATA%\ScreenMate\plugin-storage\&lt;id&gt;.json</c>（原子写入）。
///
/// <para>为什么不用 <c>localStorage</c>（docs/design/42-plugin-standard.md）：
/// 所有插件跑在同一个页面源里，<c>localStorage</c> 是全插件共享的——任何插件都能读写别的插件的缓存，
/// 既是命名冲突也是数据泄露面；而且 localStorage 里的东西和设置混在一起，卸载后还会残留。
/// 宿主按 <c>pluginId</c> 分文件存，卸载插件时一起删掉，并限定 key 字符集与容量。</para>
///
/// <para>只允许 JSON 值；单值 ≤16KB、单插件总量 ≤128KB（缓存不是数据库，放不下的应当走
/// <c>settings</c> 或重新拉取）。</para>
/// </summary>
public sealed class PluginStorageStore
{
    public const int MaxKeyLength = 64;

    public const int MaxValueBytes = 16 * 1024;

    public const int MaxTotalBytes = 128 * 1024;

    private static readonly Regex KeyPattern =
        new("^[A-Za-z0-9][A-Za-z0-9_.-]{0,63}$", RegexOptions.Compiled);

    private readonly string _root;
    private readonly object _gate = new();

    public PluginStorageStore(string root)
    {
        _root = root;
    }

    /// <summary>key 是否合法（字母或数字开头，字母/数字/点/横线/下划线，≤64）。</summary>
    public static bool IsValidKey(string? key)
        => !string.IsNullOrEmpty(key) && KeyPattern.IsMatch(key);

    /// <summary>读一个 key；不存在返回 null。</summary>
    public JsonElement? Get(string pluginId, string key)
    {
        lock (_gate)
        {
            var values = LoadCore(pluginId);
            return values.TryGetValue(key, out var value) ? value.Clone() : null;
        }
    }

    /// <summary>写一个 key（值必须是合法 JSON，且不超体积上限）。</summary>
    public void Set(string pluginId, string key, JsonElement value)
    {
        if (!IsValidKey(key))
        {
            throw new InvalidOperationException($"存储 key 非法：{key}（字母/数字开头，字母/数字/点/横线/下划线，≤{MaxKeyLength}）。");
        }

        var valueBytes = JsonSerializer.SerializeToUtf8Bytes(value).Length;
        if (valueBytes > MaxValueBytes)
        {
            throw new InvalidOperationException($"存储值过大（{valueBytes} 字节，上限 {MaxValueBytes}）。");
        }

        lock (_gate)
        {
            var values = LoadCore(pluginId);
            values[key] = value.Clone();

            var totalBytes = JsonSerializer.SerializeToUtf8Bytes(values).Length;
            if (totalBytes > MaxTotalBytes)
            {
                throw new InvalidOperationException($"插件存储已满（上限 {MaxTotalBytes} 字节）。");
            }

            SaveCore(pluginId, values);
        }
    }

    /// <summary>删一个 key；返回它原本是否存在。</summary>
    public bool Remove(string pluginId, string key)
    {
        lock (_gate)
        {
            var values = LoadCore(pluginId);
            if (!values.Remove(key))
            {
                return false;
            }

            SaveCore(pluginId, values);
            return true;
        }
    }

    /// <summary>删掉某个插件的全部存储（卸载插件时调用）。</summary>
    public void Delete(string pluginId)
    {
        lock (_gate)
        {
            var path = PathFor(pluginId);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private Dictionary<string, JsonElement> LoadCore(string pluginId)
    {
        var path = PathFor(pluginId);
        if (!File.Exists(path))
        {
            return new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        }

        try
        {
            var json = File.ReadAllText(path);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
            return parsed is null
                ? new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                : new Dictionary<string, JsonElement>(parsed, StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            // 存储损坏不让插件起不来：当作空存储（插件自己会回退到无缓存）。
            return new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        }
    }

    private void SaveCore(string pluginId, Dictionary<string, JsonElement> values)
    {
        Directory.CreateDirectory(_root);
        var path = PathFor(pluginId);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(values, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, path, overwrite: true);
    }

    private string PathFor(string pluginId)
    {
        var safe = string.Concat(pluginId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_'));
        return Path.Combine(_root, safe + ".json");
    }
}
