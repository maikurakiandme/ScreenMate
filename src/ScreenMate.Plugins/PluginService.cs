using ScreenMate.Core.Settings;
using ScreenMate.Plugins;
using System.Text.Json;

namespace ScreenMate.Plugins;

/// <summary>示例插件（随包，用户可一键安装到用户插件目录）。</summary>
/// <param name="Id">插件 id。</param>
/// <param name="Name">显示名。</param>
/// <param name="Version">版本。</param>
/// <param name="Icon">图标文字（可选，老插件的 emoji 回退）。</param>
/// <param name="Description">一句话说明（可选）。</param>
/// <param name="Installed">是否已经装到用户插件目录。</param>
/// <param name="IconGlyph">manifest 的 <c>iconGlyph</c>（宿主 chrome 首选的单色字形；没有则回退到 <paramref name="Icon" />）。</param>
public sealed record PluginExampleInfo(
    string Id,
    string Name,
    string Version,
    string? Icon,
    string? Description,
    bool Installed,
    string? IconGlyph = null);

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
    private readonly string _examplesRoot;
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
        string? examplesRoot = null)
    {
        _settingsStore = settingsStore;
        _settings = settings;
        _pluginStore = pluginStore;
        _sources = sources;
        _log = log;
        _refresh = refresh;
        _secrets = secrets;
        _userPluginsRoot = userPluginsRoot;
        _examplesRoot = examplesRoot ?? string.Empty;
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

    /// <summary>
    /// 随包示例插件清单（设置页「示例插件」区用）。
    /// 读示例目录下的 manifest.json；解析失败的跳过（不因为一个坏示例就整个列表空掉）。
    /// </summary>
    public IReadOnlyList<PluginExampleInfo> ListExamples()
    {
        var result = new List<PluginExampleInfo>();
        if (_examplesRoot.Length == 0 || !Directory.Exists(_examplesRoot))
        {
            return result;
        }

        foreach (var dir in Directory.EnumerateDirectories(_examplesRoot))
        {
            var manifestPath = Path.Combine(dir, "manifest.json");
            if (!File.Exists(manifestPath))
            {
                continue;
            }

            PluginManifest manifest;
            try
            {
                manifest = PluginManifestParser.Parse(File.ReadAllText(manifestPath));
            }
            catch (Exception ex) when (ex is PluginManifestException or JsonException)
            {
                _log?.Invoke($"跳过示例插件 {Path.GetFileName(dir)}：{ex.Message}");
                continue;
            }

            result.Add(new PluginExampleInfo(
                manifest.Id,
                manifest.Name,
                manifest.Version,
                manifest.Icon,
                manifest.Description,
                IsInstalled(manifest.Id),
                manifest.IconGlyph));
        }

        return result;
    }

    /// <summary>安装一个随包示例插件（装到用户插件目录，可卸载）。</summary>
    public PluginInstallResult InstallExample(string exampleId)
    {
        if (!PluginInstaller.IsValidPluginId(exampleId))
        {
            return new PluginInstallResult(false, exampleId, $"示例插件 id 非法：{exampleId}");
        }

        var directory = Path.Combine(_examplesRoot, exampleId);
        if (!Directory.Exists(directory))
        {
            return new PluginInstallResult(false, exampleId, $"找不到示例插件：{exampleId}");
        }

        var result = _installer.InstallFromDirectory(directory);
        AfterInstall(result);
        return result;
    }

    /// <summary>插件是否已经装在用户插件目录里。</summary>
    private bool IsInstalled(string pluginId)
        => Directory.Exists(Path.Combine(_userPluginsRoot, pluginId));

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
