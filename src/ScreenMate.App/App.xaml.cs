using System.Windows;
using ScreenMate.App.Diagnostics;
using ScreenMate.App.Hosting;
using ScreenMate.App.Interop;
using ScreenMate.App.Tray;
using ScreenMate.App.Windows;
using ScreenMate.Content;
using ScreenMate.Core.Bridge;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Display;
using ScreenMate.Core.Net;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Startup;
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
    private SimulatedDisplayTopology? _topology;
    private ScreenContainerWindow? _container;
    private HotkeyService? _hotkey;
    private DashboardHost? _dashboard;
    private BridgeDispatcher? _bridge;
    private PluginSettingsStore? _pluginSettings;
    private PluginService? _pluginService;
    private SettingsStore? _settingsStore;
    private WallpaperHost? _wallpaper;
    private InputModeWatcher? _inputWatcher;
    private HotkeyWatcher? _emergencyWatcher;
    private StartupService? _startup;
    private SettingsWindow? _settingsWindow;
    private AppSettings _appSettings = new();
    private DateTime _lastEmergencyReset = DateTime.MinValue;
    private System.Threading.Timer? _scheduleTimer;
    private Windows.WelcomeWindow? _welcomeWindow;
    private bool _environmentErrorShown;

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
        _scheduleTimer?.Dispose();
        _inputWatcher?.Dispose();
        _emergencyWatcher?.Dispose();
        _wallpaper?.Dispose();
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
        _settingsStore = settingsStore;
        var firstRun = !File.Exists(_paths.SettingsFile);
        _appSettings = settingsStore.Load();

        _topology = new SimulatedDisplayTopology(new Win32DisplayTopology());
        _log.Info($"主屏 {_topology.Primary}；副屏 {string.Join(" / ", _topology.SecondaryScreens)}。");

        _pluginSettings = new PluginSettingsStore(_paths.PluginSettingsRoot);
        _startup = new StartupService();

        _pluginService = new PluginService(
            _paths.UserPluginsRoot,
            _paths.TempRoot,
            _settingsStore,
            _appSettings,
            _pluginSettings,
            PluginSources,
            message => _log?.Info(message),
            RefreshPlugins);

        _bridge = new BridgeDispatcher(_log);
        _bridge.PermissionResolver = pluginId => ResolvePermissions(pluginId);
        RegisterBridgeMethods(_bridge, _paths, _topology, _pluginSettings, _log);

        _dashboard = new DashboardHost(_paths, CreatePluginLoader, _bridge, _log, Dispatcher);
        _wallpaper = new WallpaperHost(_dashboard, _log);
        _wallpaper.Apply(ToWallpaperOptions(_appSettings));

        _container = new ScreenContainerWindow(_dashboard, () => _topology?.Primary ?? default);
        var surface = new ContainerSurface(
            _container,
            () => _appSettings.DashboardColumns,
            () => _wallpaper?.RootFolder);

        var clipper = new Win32CursorClipper();
        var engine = new CompatDisplayEngine(clipper, surface, message => _log.Warn(message));

        var guard = new WindowGuard(_topology, new Win32WindowEnumerator(), new Win32WindowMover(), Environment.ProcessId);
        var guardRunner = new WindowGuardRunner(guard, _log);

        var watchdogTimer = new SystemPeriodicTimer(() => _controller?.ReassertCursorClip());

        _controller = new TakeoverController(_topology, engine, watchdogTimer, guardRunner, _log);
        _controller.StateChanged += (_, state) =>
        {
            UpdateTrayState(state);
            _inputWatcher?.Resync();
        };

        _controller.InputModeChanged += (_, mode) =>
            _dashboard.SendEvent("inputModeChanged", mode == InputMode.Unlocked ? "unlocked" : "locked");

        _topology.Changed += OnTopologyChanged;
        _container.DisplayConfigurationChanged += (_, _) => _topology.Refresh();
        _container.PowerResumed += (_, _) => HandlePowerResumed();
        _dashboard.DashboardReady += (_, _) => _wallpaper?.StartRotation();

        // 过界手势：按住 Alt 解锁光标，松开裁回
        _inputWatcher = new InputModeWatcher(() => KeyboardState.IsAltDown);
        _inputWatcher.UnlockRequested += () => _controller.SetInputMode(InputMode.Unlocked);
        _inputWatcher.LockRequested += () => _controller.SetInputMode(InputMode.Locked);

        _tray = new TrayIconController(
            Path.Combine(AppContext.BaseDirectory, "tray.ico"),
            () => _controller!.ToggleAsync(),
            () => _container!.ReloadDashboard(),
            ShowSettingsWindow,
            Shutdown,
            ApplySimulation,
            ImportPluginFromDialog,
            () => _appSettings.Scenes,
            () => _appSettings.ActiveSceneId,
            ApplyScene,
            OpenLogDirectory);

        RegisterHotkey(_appSettings.EmergencyHotkey);

        UpdateTrayState(_controller.State);
        WritePluginManifest();

        // --scene <名称或id>：按场景拉起（开机自启参数 / 桌面快捷方式）。放在接管之前，先切内容再上屏。
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--scene", StringComparison.OrdinalIgnoreCase))
            {
                ApplyScene(args[i + 1]);
                break;
            }
        }

        // 场景定时切换：启动先补一次（错过的时间点触发），之后 20s 一次轻量比对。
        _scheduleTimer = new System.Threading.Timer(
            _ => SafeCheckSchedule(),
            null,
            TimeSpan.FromSeconds(3),
            TimeSpan.FromSeconds(20));

        // 首次运行：没有 settings.json = 全新安装，弹欢迎引导（只出现一次）。
        if (firstRun)
        {
            _log.Info("首次运行：显示欢迎引导。");
            ShowWelcome();
        }

        if (args.Any(arg => arg.Equals("--dev-sim", StringComparison.OrdinalIgnoreCase)))
        {
            ApplySimulation(true);
        }

        if (args.Any(arg => arg.Equals("--takeover", StringComparison.OrdinalIgnoreCase)))
        {
            _ = EnterTakeoverAsync();
        }

        if (args.Any(arg => arg.Equals("--dev-preview", StringComparison.OrdinalIgnoreCase)))
        {
            _ = ShowDevPreviewAsync();
        }

        if (args.Any(arg => arg.Equals("--settings", StringComparison.OrdinalIgnoreCase)))
        {
            ShowSettingsWindow();
        }
    }

    /// <summary>开发：开关「模拟副屏」（无外接屏时调试接管链路）。</summary>
    private void ApplySimulation(bool enabled)
    {
        var topology = _topology;
        if (topology is null)
        {
            return;
        }

        // 先切容器形态，再切拓扑：开启时预览窗口先就位，关闭时容器随降级流程撤下。
        _container?.SetPreviewMode(enabled, topology.SimulatedSecondary);
        topology.SetSimulation(enabled);
        _tray?.SetSimulationState(enabled);
        _log?.Info(enabled
            ? $"开发模拟副屏已开启：{topology.SimulatedSecondary}（容器切窗口化预览）。"
            : "开发模拟副屏已关闭。");
    }

    /// <summary>开发：直接显示仪表盘预览窗口（不进入接管模式）。</summary>
    private async Task ShowDevPreviewAsync()
    {
        var container = _container;
        var topology = _topology;
        if (container is null || topology is null)
        {
            return;
        }

        try
        {
            container.SetPreviewMode(true, topology.SimulatedSecondary);
            await container.ShowOnScreenAsync(
                topology.SimulatedSecondary,
                _appSettings.DashboardColumns,
                _wallpaper?.RootFolder);
            _log?.Info("开发预览窗口已显示（未进入接管模式）。");
        }
        catch (Exception ex)
        {
            _log?.Error("开发预览窗口显示失败。", ex);
            ShowEnvironmentError(ex.Message);
        }
    }

    /// <summary>首次运行引导窗。</summary>
    private void ShowWelcome()
    {
        var window = new Windows.WelcomeWindow(ShowSettingsWindow);
        window.Closed += (_, _) => _welcomeWindow = null;
        _welcomeWindow = window;
        window.Show();
        window.Activate();
    }

    /// <summary>托盘：打开日志目录（出问题第一步就是看日志，入口必须一步可达）。</summary>
    private void OpenLogDirectory()
    {
        if (_paths is null)
        {
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = _paths.LogDirectory,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            _log?.Error("打开日志目录失败。", ex);
            _tray?.Notify("ScreenMate", $"打开日志目录失败：{ex.Message}");
        }
    }

    /// <summary>环境类错误（如 WebView2 缺失）的人话提示，只弹一次。</summary>
    private void ShowEnvironmentError(string detail)
    {
        if (_environmentErrorShown)
        {
            return;
        }

        _environmentErrorShown = true;

        if (detail.Contains("WebView2", StringComparison.OrdinalIgnoreCase))
        {
            System.Windows.MessageBox.Show(
                "副屏内容需要 Microsoft Edge WebView2 运行时，本机似乎没有安装。\n\n"
                + "请到官方下载页安装后重新打开 ScreenMate：\n"
                + "https://developer.microsoft.com/microsoft-edge/webview2/",
                "ScreenMate：缺少运行时",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        System.Windows.MessageBox.Show(
            $"ScreenMate 启动失败：\n{detail}\n\n日志目录：{_paths?.LogDirectory}",
            "ScreenMate",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private async Task EnterTakeoverAsync()
    {
        if (_controller is null)
        {
            return;
        }

        var entered = await _controller.EnterAsync();
        if (entered)
        {
            _tray?.Notify("ScreenMate", "接管模式已启用。");
            return;
        }

        var reason = _controller.LastError ?? "未知原因";
        _tray?.Notify("ScreenMate", $"接管模式启动失败：{reason}");
        ShowEnvironmentError(reason);
    }

    /// <summary>应用场景：把场景快照写回当前设置 → 走 ApplySettings（壁纸重载 + 清单重写 + 仪表盘重载）。</summary>
    private void ApplyScene(string idOrName)
    {
        if (_settingsStore is null || _pluginService is null)
        {
            return;
        }

        var scene = _appSettings.Scenes.FirstOrDefault(s => s.Id == idOrName)
            ?? _appSettings.Scenes.FirstOrDefault(s => string.Equals(s.Name, idOrName, StringComparison.OrdinalIgnoreCase));

        if (scene is null)
        {
            _log?.Warn($"找不到场景：{idOrName}");
            return;
        }

        var installed = _pluginService.ListAll().Select(p => p.Id).ToList();
        scene.ApplyTo(_appSettings, installed);
        _settingsStore.Save(_appSettings);
        ApplySettings(_appSettings);
        _log?.Info($"已切换场景：{scene.Name}（插件 {string.Join(", ", _appSettings.PluginOrder)}）。" );
        _tray?.Notify("ScreenMate", $"已切换场景：{scene.Name}");
    }

    private PluginLoader CreatePluginLoader()
        => new PluginLoader(
            _pluginSettings!,
            _appSettings.DisabledPlugins,
            message => _log?.Info(message),
            _appSettings.PluginOrder);

    /// <summary>插件变更后刷新：重写插件清单 + 重载仪表盘（页面按清单顺序重排）。</summary>
    private void RefreshPlugins()
    {
        WritePluginManifest();
        _container?.ReloadDashboard();
    }

    /// <summary>托盘快捷导入插件（zip 包）。</summary>
    private void ImportPluginFromDialog()
    {
        var service = _pluginService;
        if (service is null)
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "导入插件（zip 包）",
            Filter = "插件包|*.zip|所有文件|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var result = service.ImportZip(dialog.FileName);
        _tray?.Notify(
            "ScreenMate",
            result.Success ? result.Message : $"导入失败：{result.Message}");
    }

    private IEnumerable<PluginSource> PluginSources()
    {
        if (_paths is null)
        {
            yield break;
        }

        yield return new PluginSource($"https://{DashboardHost.BuiltInHost}/plugins", _paths.BuiltInPluginsRoot, IsBuiltIn: true);
        yield return new PluginSource($"https://{DashboardHost.UserHost}", _paths.UserPluginsRoot);
    }

    /// <summary>重写插件清单文件（页面下次加载时读取）。</summary>
    private void WritePluginManifest()
    {
        if (_dashboard is null)
        {
            return;
        }

        var loader = CreatePluginLoader();
        _dashboard.WritePluginManifest(loader.Load(PluginSources()));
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
        if (_paths is null || _pluginSettings is null || _startup is null || _pluginService is null)
        {
            return;
        }

        if (_settingsWindow is null)
        {
            var context = new SettingsContext
            {
                Store = new SettingsStore(_paths.SettingsFile),
                Settings = _appSettings,
                PluginService = _pluginService,
                PluginTemplatePath = _paths.PluginTemplateRoot,
                LogDirectory = _paths.LogDirectory,
                PluginStore = _pluginSettings,
                Startup = _startup,
                ExecutablePath = Environment.ProcessPath ?? AppContext.BaseDirectory,
                OnSaved = ApplySettings,
            };

            _settingsWindow = new SettingsWindow(context);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }

        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    /// <summary>设置保存后的生效：热键重注册 + 壁纸重载 + 仪表盘重载。</summary>
    private void ApplySettings(AppSettings settings)
    {
        _appSettings = settings;
        _log?.Info($"设置已保存：列数 {settings.DashboardColumns}，手势 {settings.GestureModifier}，热键 {settings.EmergencyHotkey}，壁纸「{settings.WallpaperPath}」。");

        RegisterHotkey(settings.EmergencyHotkey);
        _wallpaper?.Apply(ToWallpaperOptions(settings));
        WritePluginManifest();
        _dashboard?.ApplyColumns(settings.DashboardColumns);
        _container?.ReloadDashboard();

        // 任何生效动作 = 用户意图：快照当前调度触发键，定时规则在下个规则时间点前不抢回。
        SyncScheduleTrigger();
    }

    /// <summary>把调度触发键快照到「截至此刻的最新已到点规则」并落盘。</summary>
    private void SyncScheduleTrigger()
    {
        var now = DateTime.Now;
        var rule = SceneScheduler.LatestElapsed(_appSettings.SceneSchedules, now);
        _appSettings.LastScheduleTrigger = rule is null ? string.Empty : SceneScheduler.KeyOf(rule, now);
        _settingsStore?.Save(_appSettings);
    }

    private void SafeCheckSchedule()
    {
        try
        {
            CheckSchedule();
        }
        catch (Exception ex)
        {
            _log?.Error("场景定时检查失败。", ex);
        }
    }

    /// <summary>
    /// 定时检查（语义见 docs/design/07-scene-schedule.md）：
    /// 「今天已到点的最新一条启用规则」变化时触发；手动切换在下个规则时间点前保持有效。
    /// </summary>
    private void CheckSchedule()
    {
        if (_settingsStore is null)
        {
            return;
        }

        var now = DateTime.Now;
        var rule = SceneScheduler.LatestElapsed(_appSettings.SceneSchedules, now);
        var key = rule is null ? string.Empty : SceneScheduler.KeyOf(rule, now);
        if (key == _appSettings.LastScheduleTrigger)
        {
            return;
        }

        // 先落触发键再动手（场景被删也不会无限重试）。
        _appSettings.LastScheduleTrigger = key;
        _settingsStore.Save(_appSettings);

        if (rule is null || string.Equals(rule.SceneId, _appSettings.ActiveSceneId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // 应用场景会动到热键/WebView2（HwndSource 必须在有消息泵的线程），切回 UI 线程。
        _ = Dispatcher.InvokeAsync(() =>
        {
            _log?.Info($"定时规则触发：{rule.Time:hh\\:mm} → 场景 {rule.SceneId}。");
            ApplyScene(rule.SceneId);
        });
    }

    private void RegisterHotkey(string gesture)
    {
        _hotkey?.Dispose();
        _hotkey = null;
        _emergencyWatcher?.Dispose();
        _emergencyWatcher = null;

        var parsed = HotkeyGesture.Parse(gesture);
        if (parsed is null)
        {
            _log?.Error($"无法解析紧急恢复热键：{gesture}");
            return;
        }

        try
        {
            _hotkey = new HotkeyService(parsed, () => _ = EmergencyResetAsync(), message => _log?.Info(message));
            _log?.Info($"紧急恢复热键已注册：{gesture}");
        }
        catch (Exception ex)
        {
            _log?.Error($"注册紧急恢复热键失败（{gesture}）。", ex);
            // 安全相关，必须让用户看见：还有按键轮询兕底，但要提示去换组合键。
            _tray?.Notify(
                "ScreenMate",
                $"紧急恢复热键 {gesture} 注册失败（可能被其他程序占用），已用按键轮询兕底；可在设置里换组合键。");
        }

        // 兜底：系统热键可能被其他程序抢走或收不到合成输入，轮询按键状态双保险。
        _emergencyWatcher = new HotkeyWatcher(parsed, KeyboardState.IsDown, TimeSpan.FromMilliseconds(20));
        _emergencyWatcher.Triggered += () =>
        {
            _log?.Info("检测到紧急恢复组合键按下。");
            if (_controller is { IsActive: true })
            {
                _ = EmergencyResetAsync();
            }
            else
            {
                _log?.Info("当前不在接管状态，忽略。");
            }
        };
    }

    private static WallpaperOptions ToWallpaperOptions(AppSettings settings)
        => new(
            settings.WallpaperPath,
            settings.WallpaperIntervalSeconds,
            settings.WallpaperOrder,
            settings.WallpaperFit);

    private async Task EmergencyResetAsync()
    {
        if (_controller is null)
        {
            return;
        }

        // 去抖：按键重复 / 双路径（系统热键 + 轮询）可能几乎同时触发。
        var now = DateTime.UtcNow;
        if (now - _lastEmergencyReset < TimeSpan.FromSeconds(1))
        {
            return;
        }

        _lastEmergencyReset = now;
        await _controller.EmergencyResetAsync();
        _tray?.Notify("ScreenMate", "已紧急恢复到正常模式。");
    }

    private void OnTopologyChanged(object? sender, EventArgs e)
    {
        var topology = _topology;
        var controller = _controller;
        var log = _log;
        if (topology is null || controller is null || log is null)
        {
            return;
        }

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

    /// <summary>息屏/睡眠恢复：重新定位容器并重申光标裁剪。</summary>
    private void HandlePowerResumed()
    {
        _log?.Info("系统从息屏/睡眠恢复，重新定位副屏容器。");
        _topology?.Refresh();
        _container?.ReapplyPlacement();
        _controller?.ReassertCursorClip();
    }

    /// <summary>查插件声明的权限（桥调用按权限校验）。</summary>
    private IReadOnlyList<string> ResolvePermissions(string? pluginId)
    {
        if (string.IsNullOrEmpty(pluginId))
        {
            return Array.Empty<string>();
        }

        var descriptor = CreatePluginLoader().LoadAll(PluginSources())
            .FirstOrDefault(p => string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));

        return descriptor?.Permissions ?? Array.Empty<string>();
    }

    private void RegisterBridgeMethods(
        BridgeDispatcher bridge,
        AppPaths paths,
        IDisplayTopology topology,
        PluginSettingsStore pluginSettings,
        IAppLog log)
    {
        bridge.Register("time.now", _ => DateTimeOffset.UtcNow.ToString("O"), "time");

        bridge.Register("system.info", _ => new
        {
            hostName = Environment.MachineName,
            os = Environment.OSVersion.VersionString,
            dotnet = Environment.Version.ToString(),
            app = "ScreenMate",
            primary = topology.Primary.ToString(),
            secondary = topology.SecondaryScreens.Select(s => s.ToString()).ToArray(),
        }, "system-stats");

        bridge.Register("system.stats", _ =>
        {
            var (cpu, total, available) = SystemStats.Sample();
            return new
            {
                cpuPercent = cpu,
                memoryTotalMb = total / 1024 / 1024,
                memoryUsedMb = (total - available) / 1024 / 1024,
            };
        }, "system-stats");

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

        // net.fetch：受控网络代理（协议/内网/超时/体积边界见 docs/design/04-plugin-ecosystem.md）。
        var netProxy = new NetProxy();
        bridge.RegisterAsync("net.fetch", async parameters =>
        {
            if (!_appSettings.NetProxyEnabled)
            {
                throw new InvalidOperationException("网络代理已关闭（可在设置里开启）。");
            }

            var url = ReadString(parameters, "url");
            var method = ReadString(parameters, "method") is { Length: > 0 } m ? m : "GET";
            var body = parameters.TryGetProperty("body", out var bodyEl) && bodyEl.ValueKind == System.Text.Json.JsonValueKind.String
                ? bodyEl.GetString()
                : null;
            var timeout = parameters.TryGetProperty("timeoutMs", out var timeoutEl) && timeoutEl.ValueKind == System.Text.Json.JsonValueKind.Number
                ? timeoutEl.GetInt32()
                : NetProxy.DefaultTimeoutMs;

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (parameters.TryGetProperty("headers", out var headersEl) && headersEl.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                foreach (var prop in headersEl.EnumerateObject())
                {
                    if (prop.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        headers[prop.Name] = prop.Value.GetString() ?? string.Empty;
                    }
                }
            }

            var response = await netProxy.FetchAsync(new NetFetchRequest(url, method, headers, body, timeout));
            log.Info($"[net.fetch] {method} {url} → {response.Status} {response.Error}");
            return new
            {
                ok = response.Ok,
                status = response.Status,
                contentType = response.ContentType,
                body = response.Body,
                error = response.Error,
            };
        }, "net");
    }

    private static string ReadString(System.Text.Json.JsonElement parameters, string name)
    {
        if (parameters.ValueKind == System.Text.Json.JsonValueKind.Object
            && parameters.TryGetProperty(name, out var value)
            && value.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            return value.GetString() ?? string.Empty;
        }

        return string.Empty;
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
