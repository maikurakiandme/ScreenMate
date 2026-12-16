using System.Text.Json;

namespace ScreenMate.Plugins;

/// <summary>
/// 已安装插件的来源记录（<c>installed-plugins.json</c>，在 AppData 根下，不入 web-data）：
/// id → 来源（市场 / 本地）/ 版本 / 包 sha256 / 安装时间。
///
/// <para>「已安装」列表用它显示来源徽标，市场用它判断「这个插件是不是从市场装的」。
/// 文件损坏或缺失 → 当作空记录（不影响插件加载）。写入走临时文件 + 原子替换。</para>
/// </summary>
public sealed class InstalledPluginStore
{
    private const int SchemaVersion = 1;

    private readonly string _filePath;
    private readonly Action<string>? _log;
    private readonly object _gate = new();

    public InstalledPluginStore(string filePath, Action<string>? log = null)
    {
        _filePath = filePath;
        _log = log;
    }

    /// <summary>全部记录（按 id 索引，忽略大小写）。</summary>
    public IReadOnlyDictionary<string, InstalledPluginRecord> Load()
    {
        lock (_gate)
        {
            return LoadCore();
        }
    }

    /// <summary>按 id 查一条记录；没有返回 null。</summary>
    public InstalledPluginRecord? Find(string? pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
        {
            return null;
        }

        lock (_gate)
        {
            return LoadCore().TryGetValue(pluginId, out var record) ? record : null;
        }
    }

    /// <summary>写入 / 更新一条记录。</summary>
    public void Record(InstalledPluginRecord record)
    {
        lock (_gate)
        {
            var records = LoadCore();
            records[record.Id] = record;
            SaveCore(records);
        }
    }

    /// <summary>删除一条记录（卸载时调）。</summary>
    public bool Remove(string pluginId)
    {
        lock (_gate)
        {
            var records = LoadCore();
            if (!records.Remove(pluginId))
            {
                return false;
            }

            SaveCore(records);
            return true;
        }
    }

    private Dictionary<string, InstalledPluginRecord> LoadCore()
    {
        var result = new Dictionary<string, InstalledPluginRecord>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(_filePath))
        {
            return result;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(_filePath));
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("plugins", out var plugins)
                || plugins.ValueKind != JsonValueKind.Array)
            {
                return result;
            }

            foreach (var item in plugins.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var id = StringOf(item, "id");
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                var source = StringOf(item, "source") ?? InstalledPluginSources.Local;
                var version = StringOf(item, "version") ?? string.Empty;
                var sha256 = StringOf(item, "sha256");
                var installedAt = DateTimeOffset.TryParse(StringOf(item, "installedAt"), out var parsed)
                    ? parsed
                    : DateTimeOffset.MinValue;

                result[id] = new InstalledPluginRecord(id, source, version, sha256, installedAt);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _log?.Invoke($"读取已安装插件记录失败（忽略）：{ex.Message}");
        }

        return result;
    }

    private void SaveCore(Dictionary<string, InstalledPluginRecord> records)
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(
                new
                {
                    schemaVersion = SchemaVersion,
                    plugins = records.Values
                        .OrderBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
                        .Select(r => new
                        {
                            id = r.Id,
                            source = r.Source,
                            version = r.Version,
                            sha256 = r.Sha256,
                            installedAt = r.InstalledAt.ToString("O"),
                        })
                        .ToList(),
                },
                new JsonSerializerOptions { WriteIndented = true });

            var temp = _filePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Invoke($"写入已安装插件记录失败：{ex.Message}");
        }
    }

    private static string? StringOf(JsonElement obj, string field)
        => obj.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
