namespace ScreenMate.Plugins;

/// <summary>
/// 设置页「密钥」区的显示状态（纯逻辑，有单测）：**只列在用的密钥** ——
/// 已配置的 ∪ 本次从下拉框添加的（按 manifest 声明顺序）；其余收在「添加密钥」下拉框里。
///
/// <para>单密钥插件没有可选项：始终显示那一条，不出下拉框（与旧界面行为一致）。</para>
/// <para>App 层的 <c>PluginPage</c> 只做控件胶水（建/显隐横条、读写 PasswordBox），规则全在这里。</para>
/// </summary>
public sealed class PluginSecretPanelState
{
    private readonly IReadOnlyList<PluginSecret> _secrets;
    private readonly HashSet<string> _configured = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _added = new(StringComparer.OrdinalIgnoreCase);

    public PluginSecretPanelState(IReadOnlyList<PluginSecret> secrets, IEnumerable<string>? configuredKeys = null)
    {
        _secrets = secrets;
        SetConfigured(configuredKeys);
    }

    /// <summary>manifest 声明的全部密钥（顺序即界面顺序）。</summary>
    public IReadOnlyList<PluginSecret> Secrets => _secrets;

    /// <summary>单密钥插件：始终显示那一条（没有可选的，不出下拉框）。</summary>
    public bool AlwaysShowAll => _secrets.Count <= 1;

    /// <summary>现在要显示的密钥（已配置 ∪ 本次添加；单密钥插件 = 全部）。</summary>
    public IReadOnlyList<PluginSecret> Visible => _secrets.Where(s => IsVisible(s.Key)).ToList();

    /// <summary>下拉框可选 = 还没显示的密钥。</summary>
    public IReadOnlyList<PluginSecret> Available
        => AlwaysShowAll ? Array.Empty<PluginSecret>() : _secrets.Where(s => !IsVisible(s.Key)).ToList();

    /// <summary>是否显示「添加密钥」下拉框（多密钥且还有没添加的）。</summary>
    public bool ShowPicker => !AlwaysShowAll && Available.Count > 0;

    /// <summary>某个密钥是否已配置（来自密钥存储的元信息）。</summary>
    public bool IsConfigured(string key) => _configured.Contains(key);

    /// <summary>某个密钥现在是否显示为横条。</summary>
    public bool IsVisible(string key)
    {
        var declared = _secrets.Any(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));
        if (!declared)
        {
            return false;
        }

        return AlwaysShowAll || _configured.Contains(key) || _added.Contains(key);
    }

    /// <summary>从下拉框添加一个密钥（只有声明过、且当前没显示的才生效）。</summary>
    public bool Add(string key)
    {
        if (!_secrets.Any(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase)) || IsVisible(key))
        {
            return false;
        }

        return _added.Add(key);
    }

    /// <summary>刷新「已配置」集合（保存 / 清除后从密钥存储重读元信息）。</summary>
    public void SetConfigured(IEnumerable<string>? keys)
    {
        _configured.Clear();
        if (keys is null)
        {
            return;
        }

        foreach (var key in keys)
        {
            _configured.Add(key);
        }
    }

    /// <summary>
    /// 移除本次添加的临时条目（「移除 / 清除」成功后调用）：
    /// 已不在已配置集合 → 回到下拉框；还是已配置的（如清除失败后没刷新）仍会显示。
    /// </summary>
    public bool Dismiss(string key) => _added.Remove(key);
}
