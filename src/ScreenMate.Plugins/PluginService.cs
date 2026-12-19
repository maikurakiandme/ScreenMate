using ScreenMate.Core.Settings;
using ScreenMate.Plugins;
using System.Text.Json;

namespace ScreenMate.Plugins;

/// <summary>
/// 插件管理服务：安装 / 卸载 / 排序 + 持久化设置 + 重写插件清单 + 通知宿主重载仪表盘。
/// 只依赖 Core 与 Plugins（无 UI 依赖），可在单测里覆盖整条链路。
/// </summary>
public sealed class PluginService
{
    private readonly SettingsStore _settingsStore;
    private readonly SettingsMutator? _settingsMutator;
    private readonly AppSettings _settings;
    private readonly PluginSettingsStore _pluginStore;
    private readonly PluginInstaller _installer;
    private readonly Func<IEnumerable<PluginSource>> _sources;
    private readonly Action<string> _log;
    private readonly Action _refresh;
    private readonly Core.Secrets.SecretStore? _secrets;
    private readonly PluginStorageStore? _storage;
    private readonly string _userPluginsRoot;

    public PluginService(
        string userPluginsRoot,
        string tempRoot,
        SettingsStore settingsStore,
        AppSettings settings,
        PluginSettingsStore pluginStore,
        Func<IEnumerable<PluginSource>> sources,
        Action<string> log,
        Action refresh,
        Core.Secrets.SecretStore? secrets = null,
        IEnumerable<string>? reservedPluginIds = null,
        PluginStorageStore? storage = null,
        SettingsMutator? settingsMutator = null)
    {
        _settingsStore = settingsStore;
        _settingsMutator = settingsMutator;
        _settings = settings;
        _pluginStore = pluginStore;
        _sources = sources;
        _log = log;
        _refresh = refresh;
        _secrets = secrets;
        _storage = storage;
        _userPluginsRoot = userPluginsRoot;
        _installer = new PluginInstaller(userPluginsRoot, tempRoot, log, reservedPluginIds);
    }

    /// <summary>全部插件（含被禁用的），按当前顺序排列，供设置界面展示。</summary>
    public IReadOnlyList<PluginDescriptor> ListAll()
        => CreateLoader().LoadAll(_sources());

    /// <summary>已安装但**被禁用**的插件（副屏编辑模式的「添加插件」列表用）。</summary>
    public IReadOnlyList<PluginDescriptor> ListDisabled()
    {
        var disabled = new HashSet<string>(_settings.DisabledPlugins, StringComparer.OrdinalIgnoreCase);
        return ListAll().Where(p => disabled.Contains(p.Id)).ToList();
    }

    /// <summary>从 zip 包导入插件（<c>.ScreenMate</c> 包也是 zip 容器，同一个入口）。</summary>
    public PluginInstallResult ImportZip(string zipPath)
    {
        var result = _installer.InstallFromZip(zipPath);
        AfterInstall(result);
        return result;
    }

    /// <summary>启用或禁用插件（写入 DisabledPlugins 并刷新仪表盘清单）。返回是否真的改了状态。</summary>
    public bool SetEnabled(string pluginId, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
        {
            return false;
        }

        if (!ListAll().Any(p => string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var currentlyEnabled = !_settings.DisabledPlugins.Contains(pluginId, StringComparer.OrdinalIgnoreCase);
        if (currentlyEnabled == enabled)
        {
            return false;
        }

        MutateSettings(settings =>
        {
            if (enabled)
            {
                settings.DisabledPlugins.RemoveAll(id => string.Equals(id, pluginId, StringComparison.OrdinalIgnoreCase));
            }
            else if (!settings.DisabledPlugins.Contains(pluginId, StringComparer.OrdinalIgnoreCase))
            {
                settings.DisabledPlugins.Add(pluginId);
            }
        });

        _refresh();
        return true;
    }

    /// <summary>禁用插件（下架名单命中 / 编辑模式移除时用）。返回是否真的改了状态。</summary>
    public bool Disable(string pluginId) => SetEnabled(pluginId, false);

    private void MutateSettings(Action<AppSettings> mutate)
    {
        if (_settingsMutator is not null)
        {
            _settingsMutator.Mutate(mutate);
            return;
        }

        mutate(_settings);
        _settingsStore.Save(_settings);
    }

    /// <summary>卸载用户插件（内置插件不在用户插件目录内，不会被误删）。</summary>
    public bool Uninstall(string pluginId, out string message)
    {
        if (!_installer.Uninstall(pluginId, out message))
        {
            return false;
        }

        _pluginStore.Delete(pluginId);
        _storage?.Delete(pluginId);
        _secrets?.DeletePlugin(pluginId);
        MutateSettings(settings =>
        {
            settings.DisabledPlugins.RemoveAll(id => string.Equals(id, pluginId, StringComparison.OrdinalIgnoreCase));
            settings.PluginOrder.RemoveAll(id => string.Equals(id, pluginId, StringComparison.OrdinalIgnoreCase));
        });
        _refresh();
        return true;
    }

    /// <summary>保存插件显示顺序（id 列表）。</summary>
    public void SaveOrder(IEnumerable<string> pluginIds)
    {
        var order = pluginIds.ToList();
        MutateSettings(settings => settings.PluginOrder = order);
    }

    /// <summary>保存插件启用状态（被禁用的 id 列表）。</summary>
    public void SaveDisabled(IEnumerable<string> disabledIds)
    {
        var disabled = disabledIds.ToList();
        MutateSettings(settings => settings.DisabledPlugins = disabled);
    }

    /// <summary>导入后刷新：把当前顺序写回设置（保证新插件有位置），再写清单 + 重载仪表盘。</summary>
    private void AfterInstall(PluginInstallResult result)
    {
        if (!result.Success)
        {
            _log?.Invoke($"插件导入失败：{result.Message}");
            return;
        }

        _log?.Invoke(result.Message);
        var order = ListAll().Select(p => p.Id).ToList();
        MutateSettings(settings => settings.PluginOrder = order);
        _refresh();
    }

    private PluginLoader CreateLoader()
        => new(_pluginStore, _settings.DisabledPlugins, _log, _settings.PluginOrder);
}
