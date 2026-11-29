using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenMate.Core.Secrets;

/// <summary>密钥的对外元信息（**不含明文，也不含掩码片段**——掩码会泄漏长度与前后缀）。</summary>
public sealed record SecretMeta(string Key, bool Configured, DateTimeOffset? UpdatedAt);

/// <summary>
/// 插件密钥存储：%APPDATA%\ScreenMate\secrets\&lt;pluginId&gt;.json（按插件分文件）。
/// </summary>
/// <remarks>
/// 设计约束（见 docs/design/12-token-usage-plugin.md）：
/// - 落盘内容只有 DPAPI 密文，明文只在宿主进程内短命存在；
/// - 不写日志、不进插件 JS、不进 plugin-settings（那是明文 JSON）；
/// - 卸载插件时整份删掉。
/// </remarks>
public sealed class SecretStore
{
    private sealed record Entry(string Cipher, DateTimeOffset UpdatedAt);

    private readonly string _root;

    /// <summary>写入串行化的锁（密钥文件同样是「写 tmp + 覆盖移动」）。</summary>
    private readonly object _gate = new();

    public SecretStore(string root)
    {
        _root = root;
    }

    /// <summary>取某个插件的密钥元信息（按声明顺序返回，未配置的也在列表里）。</summary>
    public IReadOnlyList<SecretMeta> GetMetadata(string pluginId, IEnumerable<string> declaredKeys)
    {
        var entries = LoadEntries(pluginId);
        var result = new List<SecretMeta>();
        foreach (var key in declaredKeys)
        {
            if (entries.TryGetValue(key, out var entry))
            {
                result.Add(new SecretMeta(key, true, entry.UpdatedAt));
            }
            else
            {
                result.Add(new SecretMeta(key, false, null));
            }
        }

        return result;
    }

    /// <summary>是否已配置。</summary>
    public bool Has(string pluginId, string key)
        => LoadEntries(pluginId).ContainsKey(key);

    /// <summary>取明文；未配置返回 false。</summary>
    public bool TryGet(string pluginId, string key, out string value)
    {
        value = string.Empty;
        if (!LoadEntries(pluginId).TryGetValue(key, out var entry))
        {
            return false;
        }

        try
        {
            var plain = SecretProtector.Unprotect(Convert.FromBase64String(entry.Cipher));
            value = System.Text.Encoding.UTF8.GetString(plain);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or System.Security.Cryptography.CryptographicException)
        {
            // 密文损坏 / 换了 Windows 账户 → 当作未配置，不让宿主起不来。
            return false;
        }
    }

    /// <summary>写入密钥（DPAPI 加密落盘）；空值等同于清除。</summary>
    public void Set(string pluginId, string key, string value)
    {
        lock (_gate)
        {
            if (string.IsNullOrEmpty(value))
            {
                Delete(pluginId, key);
                return;
            }

            var entries = LoadEntries(pluginId);
            var cipher = SecretProtector.Protect(System.Text.Encoding.UTF8.GetBytes(value));
            entries[key] = new Entry(Convert.ToBase64String(cipher), DateTimeOffset.UtcNow);

            Directory.CreateDirectory(_root);
            var path = PathFor(pluginId);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, path, overwrite: true);
        }
    }

    /// <summary>清除某个密钥；返回是否真的删掉了东西。</summary>
    public bool Delete(string pluginId, string key)
    {
        lock (_gate)
        {
            var entries = LoadEntries(pluginId);
            if (!entries.Remove(key))
            {
                return false;
            }

            var path = PathFor(pluginId);
            if (entries.Count == 0)
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                return true;
            }

            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, path, overwrite: true);
            return true;
        }
    }

    /// <summary>删掉某个插件的全部密钥（卸载插件时调用）。</summary>
    public void DeletePlugin(string pluginId)
    {
        var path = PathFor(pluginId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private Dictionary<string, Entry> LoadEntries(string pluginId)
    {
        var path = PathFor(pluginId);
        if (!File.Exists(path))
        {
            return new Dictionary<string, Entry>(StringComparer.Ordinal);
        }

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<Dictionary<string, Entry>>(json)
                ?? new Dictionary<string, Entry>(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // 密钥文件损坏 → 当作没有密钥（用户重新填一次即可），不让宿主起不来。
            return new Dictionary<string, Entry>(StringComparer.Ordinal);
        }
    }

    private string PathFor(string pluginId)
    {
        var safe = string.Concat(pluginId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        return Path.Combine(_root, safe + ".json");
    }
}
