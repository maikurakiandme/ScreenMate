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
    private readonly AppSettings _settings;
    private readonly PluginSettingsStore _pluginStore;
    private readonly PluginInstaller _installer;
    private readonly Func<IEnumerable<PluginSource>> _sources;
    private readonly Action<string> _log;
    private readonly Action _refresh;
    private readonly Core.Secrets.SecretStore? _secrets;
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
        IEnumerable<string>? reservedPluginIds = null)
    {
        _settingsStore = settingsStore;
        _settings = settings;
        _pluginStore = pluginStore;
        _sources = sources;
        _log = log;
        _refresh = refresh;
        _secrets = secrets;
        _userPluginsRoot = userPluginsRoot;
        _installer = new PluginInstaller(userPluginsRoot, tempRoot, log, reservedPluginIds);
    }

    /// <summary>全部插件（含被禁用的），按当前顺序排列，供设置界面展示。</summary>
    public IReadOnlyList<PluginDescriptor> ListAll()
        => CreateLoader().LoadAll(_sources());

    /// <summary>从 zip 包导入插件。</summary>
    public PluginInstallResult ImportZip(string zipPath)
    {
        var result = _installer.InstallFromZip(zipPath);
        AfterInstall(result);
        return result;
    }

    /// <summary>从本地目录导入插件。</summary>
    public PluginInstallResult ImportDirectory(string directory)
    {
        var result = _installer.InstallFromDirectory(directory);
        AfterInstall(result);
        return result;
    }

    /// <summary>卸载用户插件（内置插件不在用户插件目录内，不会被误删）。</summary>
    public bool Uninstall(string pluginId, out string message)
    {
        if (!_installer.Uninstall(pluginId, out message))
        {
            return false;
        }

        _pluginStore.Delete(pluginId);
        _secrets?.DeletePlugin(pluginId);
        _settings.DisabledPlugins.RemoveAll(id => string.Equals(id, pluginId, StringComparison.OrdinalIgnoreCase));
        _settings.PluginOrder.RemoveAll(id => string.Equals(id, pluginId, StringComparison.OrdinalIgnoreCase));
        _settingsStore.Save(_settings);
        _refresh();
        return true;
    }

    /// <summary>保存插件显示顺序（id 列表）。</summary>
    public void SaveOrder(IEnumerable<string> pluginIds)
    {
        _settings.PluginOrder = pluginIds.ToList();
        _settingsStore.Save(_settings);
    }

    /// <summary>保存插件启用状态（被禁用的 id 列表）。</summary>
    public void SaveDisabled(IEnumerable<string> disabledIds)
    {
        _settings.DisabledPlugins = disabledIds.ToList();
        _settingsStore.Save(_settings);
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
        _settings.PluginOrder = ListAll().Select(p => p.Id).ToList();
        _settingsStore.Save(_settings);
        _refresh();
    }

    private PluginLoader CreateLoader()
        => new(_pluginStore, _settings.DisabledPlugins, _log, _settings.PluginOrder);
}
