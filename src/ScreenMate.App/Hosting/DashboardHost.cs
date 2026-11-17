using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Plugins;

namespace ScreenMate.App.Hosting;

/// <summary>
/// 仪表盘宿主：配置 WebView2（虚拟主机映射 + 插件清单注入）、接线数据桥。
/// 虚拟主机：screenmate.local → 随包 web 目录；screenmate.user.local → 用户插件目录。
/// </summary>
public sealed class DashboardHost
{
    public const string BuiltInHost = "screenmate.local";
    public const string UserHost = "screenmate.user.local";

    private readonly AppPaths _paths;
    private readonly PluginLoader _loader;
    private readonly BridgeDispatcher _bridge;
    private readonly IAppLog _log;
    private CoreWebView2? _core;

    public DashboardHost(AppPaths paths, PluginLoader loader, BridgeDispatcher bridge, IAppLog log)
    {
        _paths = paths;
        _loader = loader;
        _bridge = bridge;
        _log = log;
    }

    public async Task EnsureReadyAsync(Microsoft.Web.WebView2.Wpf.WebView2 view, int columns = 4)
    {
        if (_core is not null && ReferenceEquals(_core, view.CoreWebView2))
        {
            return;
        }

        await view.EnsureCoreWebView2Async();
        var core = view.CoreWebView2!;
        _core = core;

        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = true;
        core.Settings.IsStatusBarEnabled = false;

        Directory.CreateDirectory(_paths.WebRoot);
        Directory.CreateDirectory(_paths.UserPluginsRoot);

        core.SetVirtualHostNameToFolderMapping(
            BuiltInHost,
            _paths.WebRoot,
            CoreWebView2HostResourceAccessKind.DenyCors);
        core.SetVirtualHostNameToFolderMapping(
            UserHost,
            _paths.UserPluginsRoot,
            CoreWebView2HostResourceAccessKind.DenyCors);

        var descriptors = _loader.Load(new[]
        {
            new PluginSource($"https://{BuiltInHost}/plugins", _paths.BuiltInPluginsRoot),
            new PluginSource($"https://{UserHost}", _paths.UserPluginsRoot),
        });

        _log.Info($"已加载插件 {descriptors.Count} 个：{string.Join(", ", descriptors.Select(d => d.Id))}");

        var json = JsonSerializer.Serialize(descriptors.Select(d => new
        {
            id = d.Id,
            name = d.Name,
            version = d.Version,
            @base = d.BaseUrl,
            entry = d.EntryUrl,
            style = d.StyleUrl,
            size = new { w = d.Width, h = d.Height },
            settings = d.Settings,
        }));

        await core.AddScriptToExecuteOnDocumentCreatedAsync($"window.__screenmate_plugins__ = {json};");
        core.WebMessageReceived += OnWebMessageReceived;
        core.NavigationCompleted += async (_, e) =>
        {
            _log.Info($"仪表盘导航完成：success={e.IsSuccess} error={e.WebErrorStatus} uri={core.Source}");
            if (!e.IsSuccess)
            {
                return;
            }

            // 自检：页面里到底挂上了几个插件、时钟内容是否在渲染。
            try
            {
                var report = await core.ExecuteScriptAsync(
                    "JSON.stringify({plugins: document.querySelectorAll('.plugin').length, " +
                    "clock: (document.querySelector('.clock') || {}).textContent || '', " +
                    "title: document.title})");
                _log.Info($"仪表盘自检：{report}");
            }
            catch (Exception ex)
            {
                _log.Error("仪表盘自检失败。", ex);
            }
        };
        core.ProcessFailed += (_, e) => _log.Error($"WebView2 进程崩溃：{e.ProcessFailedKind} / {e.ExitCode}");

        core.Navigate(BuildUrl(columns));
    }

    /// <summary>按当前设置重新导航（列数等配置随 URL 传入，页面状态保持无服务端依赖）。</summary>
    public void ApplyColumns(int columns) => _core?.Navigate(BuildUrl(columns));

    private static string BuildUrl(int columns)
        => $"https://{BuiltInHost}/index.html?columns={Math.Clamp(columns, 1, 6)}";

    /// <summary>重新加载仪表盘（插件变更后调用）。</summary>
    public void Reload() => _core?.Reload();

    /// <summary>向页面推送宿主事件（settingsChanged / inputModeChanged / visibilityChanged）。</summary>
    public void SendEvent(string type, object payload)
    {
        var core = _core;
        if (core is null)
        {
            return;
        }

        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type, payload }));
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        var core = _core;
        if (core is null)
        {
            return;
        }

        _bridge.Handle(e.WebMessageAsJson, response => core.PostWebMessageAsJson(response));
    }
}
