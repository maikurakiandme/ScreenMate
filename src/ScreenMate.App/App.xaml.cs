using System.Windows;
using ScreenMate.App;
using ScreenMate.App.Diagnostics;
using ScreenMate.App.Hosting;
using ScreenMate.App.Interop;
using ScreenMate.App.Tray;
using ScreenMate.App.Windows;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Takeover;
using ScreenMate.Plugins;
using Application = System.Windows.Application; // WPF/WinForms 双开时的类名消歧
namespace ScreenMate.App;

/// <summary>
/// 组合根：单实例互斥 → 装配各组件 → 挂托盘与热键 → 进入消息循环。
/// </summary>
public partial class App : Application
{
    private readonly string _instanceMutexName = @"Local\ScreenMate.SingleInstance";

    private Mutex? _instanceMutex;
    private AppPaths? _paths;
    private FileAppLog? _log;
    private TrayIconController? _tray;
    private TakeoverController? _controller;
    private Win32DisplayTopology? _topology;
    private ScreenContainerWindow? _container;
    private HotkeyService? _hotkey;
    private DashboardHost? _dashboard;
    private BridgeDispatcher? _bridge;
    private PluginSettingsStore? _pluginSettings;
    private SettingsWindow? _settingsWindow;
    private AppSettings _appSettings = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(true, _instanceMutexName, out var isFirstInstance);
        if (!isFirstInstance)
        {
            Shutdown();
            return;
        }

        try
        {
            BuildApplication(e.Args);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"ScreenMate 启动失败：\n{ex.Message}\n\n日志：{_paths?.LogDirectory}",
                "ScreenMate",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkey?.Dispose();
        _tray?.Dispose();
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    private void BuildApplication(string[] args)
    {
        _paths = new AppPaths();
        _log = new FileAppLog(_paths.LogDirectory);
        _log.Info($"ScreenMate 启动（程序目录 {AppContext.BaseDirectory}）。");

        var settingsStore = new SettingsStore(_paths.SettingsFile);
        _appSettings = settingsStore.Load();
        var settings = _appSettings;

        _topology = new Win32DisplayTopology();
        _log.Info($"主屏 {_topology.Primary}；副屏 {string.Join(" / ", _topology.SecondaryScreens)}。");

        _pluginSettings = new PluginSettingsStore(_paths.PluginSettingsRoot);
        var pluginLoader = new PluginLoader(_pluginSettings, message => _log.Info(message));

        _bridge = new BridgeDispatcher(_log);
        RegisterBridgeMethods(_bridge, _paths, _topology, _pluginSettings, _log);

        _dashboard = new DashboardHost(_paths, pluginLoader, _bridge, _log);

        _container = new ScreenContainerWindow(_dashboard);
        var surface = new ContainerSurface(_container, () => _appSettings.DashboardColumns);

        var clipper = new Win32CursorClipper();
        var engine = new CompatDisplayEngine(clipper, surface, message => _log.Warn(message));

        var guard = new WindowGuard(_topology, new Win32WindowEnumerator(), new Win32WindowMover(), Environment.ProcessId);
        var guardRunner = new WindowGuardRunner(guard, _log);

        var watchdogTimer = new SystemPeriodicTimer(() => _controller?.ReassertCursorClip());

        _controller = new TakeoverController(_topology, engine, watchdogTimer, guardRunner, _log);
        _controller.StateChanged += (_, state) => UpdateTrayState(state);

        _container.DisplayConfigurationChanged += (_, _) => HandleDisplayConfigurationChanged();

        _tray = new TrayIconController(
            Path.Combine(AppContext.BaseDirectory, "tray.ico"),
            () => _controller!.ToggleAsync(),
            () => _container!.ReloadDashboard(),
            ShowSettingsWindow,
            Shutdown);

        try
        {
            _hotkey = new HotkeyService(settings.EmergencyHotkey, () => _ = EmergencyResetAsync());
        }
        catch (Exception ex)
        {
            _log.Error($"注册紧急恢复热键失败（{settings.EmergencyHotkey}）。", ex);
        }

        UpdateTrayState(_controller.State);

        if (args.Any(arg => arg.Equals("--takeover", StringComparison.OrdinalIgnoreCase)))
        {
            _ = EnterTakeoverAsync();
        }
    }

    private async Task EnterTakeoverAsync()
    {
        if (_controller is null)
        {
            return;
        }

        var entered = await _controller.EnterAsync();
        _tray?.Notify(
            "ScreenMate",
            entered ? "接管模式已启用。" : "接管模式启动失败，详见日志。");
    }

    private void UpdateTrayState(TakeoverState state)
    {
        if (_tray is null)
        {
            return;
        }

        var active = state == TakeoverState.TakeoverActive;
        _tray.SetTakeoverState(
            active,
            active ? "ScreenMate — 接管模式已启用" : "ScreenMate — 正常模式");
    }

    private void ShowSettingsWindow()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(new SettingsStore(_paths!.SettingsFile), ApplySettings);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }

        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    /// <summary>设置保存后的生效：热键重注册 + 仪表盘布局重载。</summary>
    private void ApplySettings(AppSettings settings)
    {
        _appSettings = settings;
        _log?.Info($"设置已保存：列数 {settings.DashboardColumns}，手势 {settings.GestureModifier}，热键 {settings.EmergencyHotkey}。");

        _hotkey?.Dispose();
        _hotkey = null;
        try
        {
            _hotkey = new HotkeyService(settings.EmergencyHotkey, () => _ = EmergencyResetAsync());
        }
        catch (Exception ex)
        {
            _log?.Error($"注册紧急恢复热键失败（{settings.EmergencyHotkey}）。", ex);
        }

        _dashboard?.ApplyColumns(settings.DashboardColumns);
    }

    private async Task EmergencyResetAsync()
    {
        if (_controller is null)
        {
            return;
        }

        await _controller.EmergencyResetAsync();
        _tray?.Notify("ScreenMate", "已紧急恢复到正常模式。");
    }

    private void HandleDisplayConfigurationChanged()
    {
        var topology = _topology;
        var controller = _controller;
        var log = _log;
        if (topology is null || controller is null || log is null)
        {
            return;
        }

        topology.Refresh();
        log.Info($"显示器拓扑变化：主屏 {topology.Primary}；副屏 {string.Join(" / ", topology.SecondaryScreens)}。");

        if (!topology.HasSecondary)
        {
            _ = controller.HandleDisplayLostAsync();
        }
        else
        {
            _ = controller.HandleDisplayRestoredAsync();
        }
    }

    private void RegisterBridgeMethods(
        BridgeDispatcher bridge,
        AppPaths paths,
        Win32DisplayTopology topology,
        PluginSettingsStore pluginSettings,
        IAppLog log)
    {
        bridge.Register("time.now", _ => DateTimeOffset.UtcNow.ToString("O"));

        bridge.Register("system.info", _ => new
        {
            hostName = Environment.MachineName,
            os = Environment.OSVersion.VersionString,
            dotnet = Environment.Version.ToString(),
            app = "ScreenMate",
            primary = topology.Primary.ToString(),
            secondary = topology.SecondaryScreens.Select(s => s.ToString()).ToArray(),
        });

        bridge.Register("system.stats", _ =>
        {
            var (cpu, total, available) = SystemStats.Sample();
            return new
            {
                cpuPercent = cpu,
                memoryTotalMb = total / 1024 / 1024,
                memoryUsedMb = (total - available) / 1024 / 1024,
            };
        });

        bridge.Register("settings.get", parameters =>
        {
            var pluginId = ReadPluginId(parameters);
            return pluginId is null
                ? new Dictionary<string, object?>()
                : pluginSettings.Load(pluginId).ToDictionary(p => p.Key, p => (object?)p.Value);
        });

        bridge.Register("settings.set", parameters =>
        {
            var pluginId = ReadPluginId(parameters);
            if (pluginId is null)
            {
                throw new InvalidOperationException("settings.set 缺少 pluginId。");
            }

            var current = pluginSettings.Load(pluginId).ToDictionary(p => p.Key, p => p.Value);
            if (parameters.TryGetProperty("values", out var values) && values.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                foreach (var prop in values.EnumerateObject())
                {
                    current[prop.Name] = prop.Value.Clone();
                }
            }

            pluginSettings.Save(pluginId, current);
            _dashboard?.SendEvent("settingsChanged", new { pluginId, settings = current });
            log.Info($"插件 {pluginId} 设置已更新。");
            return true;
        });

        bridge.Register("ui.setSize", _ => true);

        bridge.Register("log", parameters =>
        {
            var pluginId = ReadPluginId(parameters) ?? "unknown";
            log.Info($"[plugin:{pluginId}] {ReadMessage(parameters)}");
            return true;
        });
    }

    private static string? ReadPluginId(System.Text.Json.JsonElement parameters)
    {
        if (parameters.ValueKind == System.Text.Json.JsonValueKind.Object
            && parameters.TryGetProperty("pluginId", out var id)
            && id.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            return id.GetString();
        }

        return null;
    }

    private static string ReadMessage(System.Text.Json.JsonElement parameters)
    {
        if (parameters.ValueKind == System.Text.Json.JsonValueKind.Object
            && parameters.TryGetProperty("message", out var message)
            && message.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            return message.GetString() ?? string.Empty;
        }

        return string.Empty;
    }
}
