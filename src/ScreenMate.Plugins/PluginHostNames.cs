using System.Security.Cryptography;
using System.Text;

namespace ScreenMate.Plugins;

/// <summary>
/// 插件隔离主机名（R8，docs/archive/11-plugin-market.md §6.2）：每个插件一个独立虚拟主机
/// <c>https://p-&lt;label&gt;-&lt;hash8&gt;.screenmate.local</c>，iframe 里的插件文档与宿主页面
/// 不同源（DOM / 全局对象 / 存储全部隔离）。
///
/// <para>为什么加哈希：插件 id 允许 <c>.</c> 和 <c>_</c>（不能出现在主机名里），
/// 而且不同 id 清理后可能撞标签（<c>a.b</c> 与 <c>a-b</c> → 都是 <c>a-b</c>）→
/// 用 id 的 SHA-256 前 8 位十六进制做唯一后缀，label 只为人眼可读。</para>
///
/// <para>纯逻辑（有单测）；宿主用它生成主机名并建 host→id 的反查表（<see cref="PluginHostMap" />），
/// **绝不从插件上报的消息里读 pluginId**（身份只认消息来源 host）。</para>
/// </summary>
public static class PluginHostNames
{
    /// <summary>插件虚拟主机的域名后缀（与应用自己的 <c>screenmate.local</c> 同一个父域）。</summary>
    public const string DomainSuffix = ".screenmate.local";

    /// <summary>主机名标签前缀（区分「插件主机」与宿主自己的子域）。</summary>
    public const string LabelPrefix = "p-";

    /// <summary>可读标签的最大长度（DNS 标签总长上限 63，含前缀与哈希要留余量）。</summary>
    public const int MaxReadableLabelLength = 24;

    /// <summary>哈希后缀长度（十六进制字符数）。</summary>
    public const int HashLength = 8;

    /// <summary>生成某插件的隔离主机名；id 不合法时抛 <see cref="ArgumentException" />。</summary>
    public static string HostFor(string pluginId)
    {
        if (!PluginStandard.IsValidId(pluginId))
        {
            throw new ArgumentException($"非法插件 id：{pluginId}", nameof(pluginId));
        }

        return LabelPrefix + ReadableLabel(pluginId) + "-" + Hash(pluginId) + DomainSuffix;
    }

    /// <summary>
    /// 只由 id 生成的可读标签：小写、只保留 <c>[a-z0-9]</c>、其余字符折叠成一个 <c>-</c>、
    /// 去掉首尾 <c>-</c>、超长截断；全空时退化为 <c>plugin</c>。
    /// </summary>
    public static string ReadableLabel(string pluginId)
    {
        var lower = (pluginId ?? string.Empty).ToLowerInvariant();
        var sb = new StringBuilder(lower.Length);
        var lastDash = false;
        foreach (var ch in lower)
        {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                sb.Append(ch);
                lastDash = false;
            }
            else if (!lastDash && sb.Length > 0)
            {
                sb.Append('-');
                lastDash = true;
            }
        }

        var label = sb.ToString().Trim('-');
        if (label.Length > MaxReadableLabelLength)
        {
            label = label[..MaxReadableLabelLength].Trim('-');
        }

        return label.Length == 0 ? "plugin" : label;
    }

    /// <summary>id 的唯一哈希后缀（SHA-256 十六进制前 <see cref="HashLength" /> 位，小写）。</summary>
    public static string Hash(string pluginId)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(pluginId ?? string.Empty));
        var hex = Convert.ToHexStringLower(bytes);
        return hex[..HashLength];
    }
}

/// <summary>
/// 插件主机名登记表：id ⇄ host 双向映射。
/// 宿主用它把「WebView2 消息来源 URI 的 host」反查成真实 pluginId（R8 的身份来源），
/// 也用它给 iframe 生成 URL。线程安全（宿主 UI 线程读写 + 后台查询）。
/// </summary>
public sealed class PluginHostMap
{
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _byHost = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _byId = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>登记一个插件 id（重复登记同一 id 幂等）。</summary>
    public void Add(string pluginId)
    {
        if (!PluginStandard.IsValidId(pluginId))
        {
            throw new ArgumentException($"非法插件 id：{pluginId}", nameof(pluginId));
        }

        var host = PluginHostNames.HostFor(pluginId);
        lock (_gate)
        {
            _byHost[host] = pluginId;
            _byId[pluginId] = host;
        }
    }

    /// <summary>用加载到的最新描述列表重建（旧的插件被移除后主机名随之失效）。</summary>
    public void Rebuild(IEnumerable<string> pluginIds)
    {
        lock (_gate)
        {
            _byHost.Clear();
            _byId.Clear();
        }

        foreach (var id in pluginIds)
        {
            Add(id);
        }
    }

    /// <summary>由消息来源 host 反查真实 pluginId（未知 host → null）。</summary>
    public string? ResolvePluginId(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return null;
        }

        lock (_gate)
        {
            return _byHost.TryGetValue(host, out var id) ? id : null;
        }
    }

    /// <summary>某插件的主机名（未登记 → null）。</summary>
    public string? HostOf(string? pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
        {
            return null;
        }

        lock (_gate)
        {
            return _byId.TryGetValue(pluginId, out var host) ? host : null;
        }
    }

    /// <summary>当前登记的全部主机名。</summary>
    public IReadOnlyList<string> Hosts
    {
        get
        {
            lock (_gate)
            {
                return _byHost.Keys.ToList();
            }
        }
    }

    /// <summary>当前登记的插件数量。</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _byHost.Count;
            }
        }
    }
}
