using System.Collections.Concurrent;
using System.Text.Json;

namespace ScreenMate.Plugins;

/// <summary>
/// 插件设置存储：%APPDATA%\ScreenMate\plugin-settings\&lt;id&gt;.json（原子写入）。
///
/// <para>读取走**内存缓存 + 文件戳校验**（docs/research/10）：数据桥的 <c>settings.get</c>
/// 在 UI 线程上执行，100 个插件启动各读一次盘 = 100 次同步文件读；缓存后只有第一次读盘。
/// 文件戳（修改时间 + 长度）不一致时重读——另一个 <see cref="PluginSettingsStore" /> 实例
/// 或外部改了文件也能立刻看到（卸载插件会删设置文件）。</para>
/// </summary>
public sealed class PluginSettingsStore
{
    private sealed record CacheEntry(long Stamp, IReadOnlyDictionary<string, JsonElement> Value);

    private readonly string _root;
    private readonly ConcurrentDictionary<string, CacheEntry> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    public PluginSettingsStore(string root)
    {
        _root = root;
        MigrateLegacyCalendarSettings();
    }

    public IReadOnlyDictionary<string, JsonElement> Load(string pluginId)
    {
        var path = PathFor(pluginId);
        var stamp = StampOf(path);
        if (_cache.TryGetValue(pluginId, out var cached) && cached.Stamp == stamp)
        {
            return cached.Value;
        }

        if (stamp < 0)
        {
            _cache.TryRemove(pluginId, out _);
            return new Dictionary<string, JsonElement>();
        }

        var value = LoadFromDisk(path);
        _cache[pluginId] = new CacheEntry(stamp, value);
        return value;
    }

    public void Save(string pluginId, IReadOnlyDictionary<string, JsonElement> values)
    {
        Directory.CreateDirectory(_root);
        var path = PathFor(pluginId);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(values, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, path, overwrite: true);

        // 写盘成功才更新缓存（写失败时内存与文件保持一致）。
        _cache[pluginId] = new CacheEntry(StampOf(path), new Dictionary<string, JsonElement>(values));
    }

    /// <summary>
    /// 月历并入「时间」插件后的设置迁移（2026-12-24，docs/design/46 §六）：
    /// 旧 <c>calendar.json</c> 的 <c>showHolidays</c> / <c>showLunar</c> 抄到 <c>clock.json</c>
    /// （不覆盖 clock 已有值），随后删掉旧文件。幂等。
    /// </summary>
    public void MigrateLegacyCalendarSettings()
    {
        const string legacyId = "calendar";
        const string clockId = "clock";
        var legacy = Load(legacyId);
        if (legacy.Count == 0)
        {
            return;
        }

        var current = new Dictionary<string, JsonElement>(Load(clockId));
        var changed = false;
        foreach (var key in new[] { "showHolidays", "showLunar" })
        {
            if (legacy.TryGetValue(key, out var value) && !current.ContainsKey(key))
            {
                current[key] = value.Clone();
                changed = true;
            }
        }

        if (changed)
        {
            Save(clockId, current);
        }

        Delete(legacyId);
    }

    /// <summary>删除某个插件的设置（卸载插件时调用）。</summary>
    public void Delete(string pluginId)
    {
        var path = PathFor(pluginId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        _cache.TryRemove(pluginId, out _);
    }

    /// <summary>文件戳：修改时间 + 长度；文件不存在返回 -1。每次 Load 只做一次 stat（不读内容）。</summary>
    private static long StampOf(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            return -1;
        }

        return info.LastWriteTimeUtc.Ticks * 31 + info.Length;
    }

    private static IReadOnlyDictionary<string, JsonElement> LoadFromDisk(string path)
    {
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

    private string PathFor(string pluginId)
    {
        var safe = string.Concat(pluginId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        return Path.Combine(_root, safe + ".json");
    }
}
