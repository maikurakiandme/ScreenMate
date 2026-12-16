using ScreenMate.App.Hosting;
using ScreenMate.App.Update;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Settings;
using ScreenMate.Plugins;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 插件清单 / 目录缓存的接线层（2026-12-13 从组合根抽出来）。
///
/// <para>管四件事：插件来源（内置 + 用户目录）与加载器工厂；
/// 目录缓存（<see cref="PluginCatalog" />，桥调用不再每次扫盘，docs/design/15 §P1-1）；
/// 插件清单文件的写出（页面按清单顺序重排）；「用户插件不得同名覆盖内置 id」的保留清单。</para>
///
/// <para><b>为什么单独一类</b>：这些方法以前散在组合根各处（<c>RefreshPlugins</c> /
/// <c>BuiltInPluginIds</c> / <c>WritePluginManifest</c> / <c>CreatePluginLoader</c> …），
/// 彼此共享同一个目录缓存实例，拆开看谁持有缓存都费劲。</para>
/// </summary>
public sealed class PluginCatalogCoordinator
{
    private readonly Func<AppPaths?> _paths;
    private readonly Func<AppSettings> _settings;
    private readonly Func<DashboardHost?> _dashboard;
    private readonly Func<PluginService?> _pluginService;
    private readonly PluginSettingsStore _pluginSettings;
    private readonly Action _reloadDashboard;
    private readonly IAppLog _log;
    private readonly PluginCatalog _catalog;

    public PluginCatalogCoordinator(
        Func<AppPaths?> paths,
        Func<AppSettings> settings,
        Func<DashboardHost?> dashboard,
        Func<PluginService?> pluginService,
        PluginSettingsStore pluginSettings,
        Action reloadDashboard,
        IAppLog log)
    {
        _paths = paths;
        _settings = settings;
        _dashboard = dashboard;
        _pluginService = pluginService;
        _pluginSettings = pluginSettings;
        _reloadDashboard = reloadDashboard;
        _log = log;
        _catalog = new PluginCatalog(PluginSources, CreatePluginLoader);
    }

    /// <summary>目录缓存（给需要 <see cref="PluginCatalog" /> 实例的组件，如数据桥）。</summary>
    public PluginCatalog Catalog => _catalog;

    /// <summary>插件变更后刷新：作废目录缓存 + 重写插件清单 + 重载仪表盘。</summary>
    public void Refresh()
    {
        _catalog.Invalidate();
        WriteManifest();
        _reloadDashboard();
    }

    /// <summary>只作废目录缓存（设置里改了启用/禁用但不重载页面时）。</summary>
    public void Invalidate() => _catalog.Invalidate();

    /// <summary>查插件声明的权限（桥调用按权限校验）。走目录缓存，不重复扫盘。</summary>
    public IReadOnlyList<string> ResolvePermissions(string? pluginId)
    {
        if (string.IsNullOrEmpty(pluginId))
        {
            return Array.Empty<string>();
        }

        var descriptor = _catalog.Find(pluginId);
        return descriptor?.Permissions ?? Array.Empty<string>();
    }

    /// <summary>按 id 查插件（托盘用量等宿主代取场景）。</summary>
    public PluginDescriptor? Find(string? pluginId) => _catalog.Find(pluginId);

    /// <summary>重写插件清单文件（页面下次加载时读取）。</summary>
    public void WriteManifest()
    {
        if (_dashboard() is not { } dashboard)
        {
            return;
        }

        dashboard.WritePluginManifest(CreatePluginLoader().Load(PluginSources()));
    }

    /// <summary>内置插件 id 清单（用户插件不得同名覆盖）。</summary>
    public IEnumerable<string> BuiltInPluginIds()
    {
        var paths = _paths();
        if (paths is null || !Directory.Exists(paths.BuiltInPluginsRoot))
        {
            return Array.Empty<string>();
        }

        return Directory.EnumerateDirectories(paths.BuiltInPluginsRoot)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrEmpty(name))
            .Select(name => name!)
            .ToList();
    }

    /// <summary>插件来源：内置（只读虚拟主机）+ 用户插件目录。</summary>
    public IEnumerable<PluginSource> PluginSources()
    {
        var paths = _paths();
        if (paths is null)
        {
            yield break;
        }

        yield return new PluginSource($"https://{DashboardHost.BuiltInHost}/plugins", paths.BuiltInPluginsRoot, IsBuiltIn: true);
        yield return new PluginSource($"https://{DashboardHost.UserHost}", paths.UserPluginsRoot);
    }

    /// <summary>新建一个插件加载器（按当前生效设置的顺序与禁用清单）。</summary>
    public PluginLoader CreatePluginLoader()
        => new(
            _pluginSettings,
            _settings().DisabledPlugins,
            message => _log.Info(message),
            _settings().PluginOrder,
            UpdateConfiguration.CurrentVersion);

    /// <summary>当前启用的插件 id（按副屏显示顺序；场景快照用）。</summary>
    /// <remarks>排序规则只有一份实现：<see cref="PluginOrderResolver"/>（Plugins 层，有单测）。</remarks>
    public List<string> EnabledInUiOrder()
    {
        var installed = _pluginService()?.ListAll().Select(p => p.Id).ToList() ?? new List<string>();

        return PluginOrderResolver
            .EnabledInUiOrder(installed, _settings().PluginOrder, _settings().DisabledPlugins)
            .ToList();
    }
}
