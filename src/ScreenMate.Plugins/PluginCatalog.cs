namespace ScreenMate.Plugins;

/// <summary>
/// 插件目录缓存：把「扫目录 + 解析 manifest + 读插件设置」的结果缓存起来。
///
/// <para>为什么需要：宿主在每次桥调用（权限校验、密钥元信息、带密钥请求）时都会重新加载一遍插件，
/// 等于每 5 分钟一次的用量轮询就全盘扫一次插件目录 + 读一遍所有插件的设置文件（docs/design/15 §P1-1）。
/// 插件增删、设置保存、插件设置变更时调用 <see cref="Invalidate"/> 让缓存失效。</para>
/// </summary>
public sealed class PluginCatalog
{
    private readonly Func<IEnumerable<PluginSource>> _sources;
    private readonly Func<PluginLoader> _loaderFactory;
    private readonly object _gate = new();

    private Dictionary<string, PluginDescriptor> _byId = new(StringComparer.OrdinalIgnoreCase);
    private List<PluginDescriptor> _enabled = new();
    private List<PluginDescriptor> _all = new();
    private bool _loaded;

    public PluginCatalog(Func<IEnumerable<PluginSource>> sources, Func<PluginLoader> loaderFactory)
    {
        _sources = sources;
        _loaderFactory = loaderFactory;
    }

    /// <summary>当前启用的插件（按显示顺序）。</summary>
    public IReadOnlyList<PluginDescriptor> Enabled()
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _enabled;
        }
    }

    /// <summary>全部插件（含被禁用的，供插件管理界面展示）。</summary>
    public IReadOnlyList<PluginDescriptor> All()
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _all;
        }
    }

    /// <summary>按 id 找插件；找不到返回 null。</summary>
    public PluginDescriptor? Find(string? pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
        {
            return null;
        }

        lock (_gate)
        {
            EnsureLoaded();
            return _byId.TryGetValue(pluginId, out var descriptor) ? descriptor : null;
        }
    }

    /// <summary>让缓存失效（插件增删、设置保存、插件设置变更时调用）。</summary>
    public void Invalidate()
    {
        lock (_gate)
        {
            _loaded = false;
            _byId = new Dictionary<string, PluginDescriptor>(StringComparer.OrdinalIgnoreCase);
            _enabled = new List<PluginDescriptor>();
            _all = new List<PluginDescriptor>();
        }
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        var loader = _loaderFactory();
        var sources = _sources().ToList();
        _enabled = loader.Load(sources).ToList();
        _all = loader.LoadAll(sources).ToList();
        _byId = _all.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
        _loaded = true;
    }
}
