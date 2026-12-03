using System;
using System.Linq;
using System.Windows;
using ScreenMate.App.Diagnostics;
using ScreenMate.App.Hosting;
using ScreenMate.App.Interop;
using ScreenMate.App.Tray;
using ScreenMate.App.Windows;
using ScreenMate.Content;
using ScreenMate.Content.Hosting;
using ScreenMate.Core.Bridge;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Display;
using ScreenMate.Core.Net;
using ScreenMate.Core.Secrets;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Startup;
using ScreenMate.Core.Takeover;
using ScreenMate.Core.Tray;
using ScreenMate.Core.Update;
using ScreenMate.Plugins;
using ScreenMate.App.Update;
using Velopack;
using Application = System.Windows.Application; // WPF/WinForms 双开时的类名消歧

namespace ScreenMate.App;

/// <summary>
/// 组合根：单实例互斥 → 装配各组件 → 挂托盘与热键 → 进入消息循环。
/// </summary>
public partial class App : Application
{
    private readonly string _instanceMutexName = @"Local\ScreenMate.SingleInstance";

    /// <summary>「把我显示出来」信号事件名：第二个实例用它通知已在运行的实例。</summary>
    private const string ShowRequestEventName = @"Local\ScreenMate.ShowRequest";

    /// <summary>等互斥体的时长：已有实例正在退出时，等一下就能接管，不必让用户重试。</summary>
    private static readonly TimeSpan InstanceMutexWait = TimeSpan.FromSeconds(3);

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showRequestEvent;
    private Thread? _showRequestThread;
    private AppPaths? _paths;
    private FileAppLog? _log;
    private TrayIconController? _tray;
    private TokenUsageTrayService? _tokenTray;

    /// <summary>托盘信息区（宿主能力；插件往里发布内容，docs/archive/25）。</summary>
    private readonly TrayInfoService _trayInfo = new();
    private TakeoverController? _controller;
    private SimulatedDisplayTopology? _topology;
    private ScreenContainerWindow? _container;
    private HotkeyService? _hotkey;
    private DashboardHost? _dashboard;
    private BridgeDispatcher? _bridge;
    private PluginSettingsStore? _pluginSettings;
    private SecretStore? _secrets;
    private PluginService? _pluginService;
    private SettingsStore? _settingsStore;
    private WallpaperHost? _wallpaper;
    private InputModeWatcher? _inputWatcher;
    private HotkeyWatcher? _emergencyWatcher;
    private StartupService? _startup;
    private SettingsWindow? _settingsWindow;
    private AppSettings _appSettings = new();
    private SecondaryScreenProvider? _secondaryProvider;
    private HostedAppManager? _hostedApp;
    private DateTime _lastEmergencyReset = DateTime.MinValue;
    private System.Threading.Timer? _scheduleTimer;
    private System.Threading.Timer? _zOrderTimer;
    private ForegroundWatcher? _foregroundWatcher;
    private CompatDisplayEngine? _engine;
    private CursorSlotSwapper? _seamClipper;
    private MousePositionTracker? _mouseTracker;
    private bool _clipTamperNotified;
    private Windows.WelcomeWindow? _welcomeWindow;
    private bool _environmentErrorShown;
    private VelopackUpdateService? _updateService;

    /// <summary>GDI 对象数看门狗（句柄泄漏的早期预警，docs/design/28）。</summary>
    private Diagnostics.GdiUsageWatcher? _gdiWatcher;

    /// <summary>上次拓扑对账时的快照（拓扑变化计划器比较前后用；null = 还没对过账）。</summary>
    private TopologySnapshot? _lastTopologySnapshot;

    /// <summary>拓扑变化去抖：dock 插拔会连发多次事件，等枚举稳定再对账。</summary>
    private System.Windows.Threading.DispatcherTimer? _topologyDebounce;

    /// <summary>开发预览窗是否在展示（被「无条件清理」撤掉后要补回来）。</summary>
    private bool _devPreviewShown;

    /// <summary>
    /// 未处理异常的提醒节流（同一错误 10 分钟内只弹一次托盘；docs/design/26）。
    /// 没有它，渲染目标死掉后每条窗口消息都抛一次 → 托盘被几十条「未知错误」轰炸。
    /// </summary>
    private readonly Core.Diagnostics.ErrorAlertThrottle _errorAlerts =
        new(TimeSpan.FromMinutes(10));

    /// <summary>上次渲染目标恢复（重建窗口）的时间：重建本身可能再抛，3 分钟内不重试。</summary>
    private DateTime _lastRenderRecovery = DateTime.MinValue;

    /// <summary>插件目录缓存（避免每次桥调用都扫盘，docs/design/15 §P1-1）。</summary>
    private PluginCatalog? _pluginCatalog;

    /// <summary>命令行参数（解析一次，全局复用）。</summary>
    private CommandLineOptions? _commandLine;

    /// <summary>入口阶段就建好的日志（Velopack 启动钩子需要，早于 App 实例）。</summary>
    private static FileAppLog? _bootstrapLog;

    /// <summary>
    /// 应用入口。WPF 默认会自己生成 Program.Main，但更新框架要求 VelopackApp 的启动钩子
    /// 必须跑在所有其它启动逻辑之前，所以这里接管入口（csproj 里用 StartupObject 指定本类）。
    /// </summary>
    [STAThread]
    public static void Main(string[] args)
    {
        try
        {
            _bootstrapLog = new FileAppLog(new AppPaths().LogDirectory);
        }
        catch (Exception)
        {
            // 日志目录不可写时不阻塞启动。
        }

        try
        {
            VelopackApp.Build()
                .SetLogger(new VelopackLogAdapter(_bootstrapLog))
                .Run();
        }
        catch (Exception ex)
        {
            _bootstrapLog?.Error("Velopack 启动钩子异常", ex);
        }

        // 光标看门狗模式：等主进程退出后把系统光标恢复回来（主进程崩了时光标才不会一直消失）。
        // 必须在这里就分流：不能进 WPF 主程序（会抢单实例互斥体）。
        if (CursorGuard.TryRunGuard(args, message => _bootstrapLog?.Info(message)))
        {
            return;
        }

        // GDI 泄漏探针（诊断工具）：在单实例互斥体之前分流，不影响正在运行的实例。
        if (args.Any(a => a.Equals("--gdi-probe", StringComparison.OrdinalIgnoreCase)))
        {
            Diagnostics.GdiProbe.Run(message => _bootstrapLog?.Info(message));
            return;
        }

        // WinForms 的未处理异常：绝不能让 WinForms 弹自己的错误对话框。
        //
        // <para><b>为什么必须在这里</b>（2026-12-02 真机事故）：WinForms 的
        // <see cref="System.Windows.Forms.Application.ThreadException"/> 默认行为是弹
        // <c>ThreadExceptionDialog</c>；而这个对话框的构造函数会去取系统图标
        // （<c>SystemIcons.GetStockIcon</c>），在本机它抛
        // 「Win32 handle that was passed to Icon is not valid or is the wrong type」
        // → 二次异常从 WndProc 里逃出去 → 整个进程直接崩掉（0xc000041d）。
        // 也就是说：<b>一个本可恢复的小异常，会被 WinForms 的错误对话框变成致命崩溃</b>。
        // 这里改成「自己处理、只记日志」，WPF 侧的错误处理链（DispatcherUnhandledException）同理。</para>
        try
        {
            System.Windows.Forms.Application.SetUnhandledExceptionMode(
                System.Windows.Forms.UnhandledExceptionMode.CatchException);
            System.Windows.Forms.Application.ThreadException += (_, e) =>
                _bootstrapLog?.Error("WinForms 线程异常（已拦截，不弹窗）。", e.Exception);
        }
        catch (Exception ex)
        {
            _bootstrapLog?.Error("设置 WinForms 异常处理模式失败。", ex);
        }

        // 其它两层「最后一根稻草」的异常源：只记日志（记不记得住另说，但别静默）。
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var ex = e.ExceptionObject as Exception;
            _bootstrapLog?.Error($"AppDomain 未处理异常（terminating={e.IsTerminating}）。", ex);
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            _bootstrapLog?.Error("未观察到的 Task 异常。", e.Exception);
            e.SetObserved();
        };

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // UI 线程的未处理异常不再直接带崩进程：接管模式死掉 = 光标被裁在主屏里出不来，
        // 比带着一个 UI 小毛病继续跑更糟糕。记日志 + 托盘提示，然后继续。
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        // 单实例：用「带超时的等待」而不是「构造时判定是不是第一个」。
        // 构造判定有个坑：已有实例正在退出（更新后重启 / 崩溃残留）时，新实例会被判成
        // 「不是第一个」而直接退出 —— 用户看到的就是「点击图标毫无反应」。
        _instanceMutex = new Mutex(false, _instanceMutexName);
        var ownsMutex = false;
        try
        {
            ownsMutex = _instanceMutex.WaitOne(InstanceMutexWait);
        }
        catch (AbandonedMutexException)
        {
            // 持有者进程崩了(mutex 没人释放)：所有权已经转给我们，直接接管。
            ownsMutex = true;
        }

        if (!ownsMutex)
        {
            // 真的已有实例在跑 → 通知它显示一下（让用户看到反应），自己退出。
            _bootstrapLog?.Info("检测到已有实例在运行，本次启动退出。");
            RequestExistingInstanceToShow();
            Shutdown();
            return;
        }

        StartShowRequestListener();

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
        PrepareForExit();
        base.OnExit(e);
    }

    /// <summary>
    /// UI 线程未处理异常：记录后继续运行，不让整个程序（含接管模式）死掉。
    ///
    /// <para><b>同一个错误不连环弹</b>（docs/design/26）：2026-12-02 真机事故，WPF 渲染目标死掉后
    /// 每条窗口消息都抛同一个 OutOfMemoryException → 每次都弹托盘 → 用户被几十条
    /// 「出现了一个未处理的错误」轰炸。现在：同一错误 10 分钟内只提醒一次，重复的计数、
    /// 随下次提醒汇总；渲染目标死掉则直接重建窗口自愈。</para>
    /// </summary>
    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        var exception = e.Exception;
        var renderFailure = Core.Diagnostics.RenderFailureClassifier.IsRenderTargetFailure(exception);
        var decision = _errorAlerts.Register(Core.Diagnostics.ErrorAlertThrottle.KeyOf(exception), DateTimeOffset.Now);

        if (decision.IsNewBurst)
        {
            _log?.Error("UI 线程未处理异常（已拦截，程序继续运行）。", exception);
            if (decision.SuppressedSinceLastAlert > 0)
            {
                _log?.Warn($"同一错误在此前的冷却窗口内重复 {decision.SuppressedSinceLastAlert} 次（重复记录与提醒已抑制）。 ");
            }
        }

        if (renderFailure)
        {
            // 渲染目标死掉的唯一恢复方式是换新窗口（新 HwndTarget）；内部自限频。
            RecoverFromRenderFailure();
        }

        if (decision.ShouldAlert)
        {
            _tray?.Notify("ScreenMate", renderFailure
                ? "界面渲染出现异常，已尝试自动重建窗口（详情见日志）。"
                : $"出现了一个未处理的错误（已记录到日志）：{exception.Message}");
        }

        e.Handled = true;
    }

    /// <summary>容器窗口的系统事件接线（重建窗口后要对新窗口重接）。</summary>
    private void WireContainerEvents(Windows.ScreenContainerWindow container)
    {
        container.DisplayConfigurationChanged += (_, _) => _topology?.Refresh();
        container.PowerResumed += (_, _) => HandlePowerResumed();
    }

    /// <summary>
    /// 渲染目标恢复：丢掉死掉的窗口、换新窗口重建（docs/design/26）。
    ///
    /// <para>WPF 的 HwndTarget 渲染目标死掉后不会自愈：该窗口的每条窗口消息都会抛
    /// OutOfMemoryException。唯一可靠恢复是换一个新窗口（新 HwndTarget）。
    /// 3 分钟内不重试：GPU 真没恢复时重建也是白建。</para>
    /// </summary>
    private void RecoverFromRenderFailure()
    {
        var now = DateTime.UtcNow;
        if (now - _lastRenderRecovery < TimeSpan.FromMinutes(3))
        {
            return;
        }

        _lastRenderRecovery = now;

        RunInBackground(async () =>
        {
            var old = _container;
            if (old is null)
            {
                return;
            }

            var placement = old.CapturePlacement();
            var wasVisible = old.IsVisible;
            var window = new Windows.ScreenContainerWindow(_dashboard!, () => _topology?.Primary ?? default);
            WireContainerEvents(window);
            _container = window;
            old.DisposeSurface();

            // 摆位状态迁移：预览态 / 上屏目标都带过去；只在原本可见时重新上屏
            // （退出接管后隐藏的容器不能被误显示）。
            placement.RestoreTo(window);
            var target = placement.PreviewMode ? placement.PreviewTarget : placement.LastTarget;
            if (wasVisible && !target.IsEmpty)
            {
                // WebView2 跟着重建：仪表盘会重新加载（DashboardReady 会补发接管/编辑状态）。
                await window.ShowOnScreenAsync(target, _appSettings.DashboardColumns, _wallpaper?.RootFolder);
            }

            _log?.Warn("渲染目标已恢复：容器窗口已重建。");
        }, "渲染目标恢复（重建窗口）");
    }

    /// <summary>
    /// 后台任务调度：未观察的 Task 异常会被静默吞掉（看起来像「什么都没发生」），
    /// 这里统一兜住并记日志（docs/design/15 §P3-2）。
    ///
    /// <para><b>必须回到 UI 线程执行</b>：接管、容器窗口、设置这些都是 WPF 对象，
    /// 只能在 UI 线程访问（真机事故：2026-11-29 冒烟时用 Task.Run 跑 --dev-preview，
    /// 直接抛「调用线程无法访问此对象」）。所以走 Dispatcher 而不是 Task.Run。</para>
    /// </summary>
    private void RunInBackground(Func<Task> action, string what)
    {
        _ = Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                _log?.Error($"后台任务「{what}」失败。", ex);
            }
        });
    }

    /// <summary>
    /// <summary>
    /// 后台线程 → UI 线程的托盘提示（托盘是 WinForms 对象，只能在 UI 线程碰）。
    /// 退出过程中调度器可能已经关了 → 那就不提示了，不能因此抛异常。
    /// </summary>
    private void NotifyFromBackground(string message)
    {
        try
        {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
            {
                return;
            }

            Dispatcher.Invoke(() => _tray?.Notify("ScreenMate", message));
        }
        catch (Exception)
        {
            // 提示失败不影响主流程。
        }
    }

    /// 退出前的清理：把托管窗口还原到原位置（否则用户找不到那个窗口）、停掉后台定时器。
    /// 更新重启走的是进程直接退出（不经过 OnExit），所以那里也要显式调一次。
    /// </summary>
    private void PrepareForExit()
    {
        _hostedApp?.Detach();
        _seamClipper?.Dispose();
        _mouseTracker?.Dispose();
        _scheduleTimer?.Dispose();
        _zOrderTimer?.Dispose();
        _inputWatcher?.Dispose();
        _emergencyWatcher?.Dispose();
        _wallpaper?.Dispose();
        _hotkey?.Dispose();
        _foregroundWatcher?.Dispose();
        _tokenTray?.Dispose();
        _tray?.Dispose();
        _gdiWatcher?.Dispose();
        _showRequestEvent?.Dispose();
        _instanceMutex?.Dispose();

        // WebView2 不释放的话，浏览器子进程可能残留（退出时白占内存）。
        _dashboard?.Dispose();
    }

    /// <summary>启动「显示请求」监听：第二个实例发信号时，让已在运行的实例给用户一个反应。</summary>
    private void StartShowRequestListener()
    {
        try
        {
            _showRequestEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowRequestEventName);
            _showRequestThread = new Thread(() =>
            {
                var handle = _showRequestEvent;
                while (handle is not null)
                {
                    try
                    {
                        if (!handle.WaitOne(TimeSpan.FromSeconds(1)))
                        {
                            continue;
                        }
                    }
                    catch (ObjectDisposedException)
                    {
                        return;
                    }

                    Dispatcher.Invoke(() =>
                    {
                        _log?.Info("收到第二个实例的「显示请求」→ 托盘提示已在运行。");
                        _tray?.Notify("ScreenMate", "ScreenMate 已在运行，托盘图标就是它。");
                    });
                }
            })
            {
                IsBackground = true,
                Name = "ScreenMate.ShowRequest",
            };
            _showRequestThread.Start();
        }
        catch (Exception ex)
        {
            _bootstrapLog?.Error("显示请求监听启动失败（不影响主功能）。", ex);
        }
    }

    /// <summary>第二个实例：通知已在运行的实例「把我显示出来」。</summary>
    private static void RequestExistingInstanceToShow()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ShowRequestEventName, out var handle))
            {
                using (handle)
                {
                    handle.Set();
                }
            }
        }
        catch (Exception)
        {
            // 通知失败无所谓：本次实例照样退出。
        }
    }

    private void BuildApplication(string[] args)
    {
        _paths = new AppPaths();
        _log = _bootstrapLog ?? new FileAppLog(_paths.LogDirectory);
        _log.Info($"ScreenMate 启动（程序目录 {AppContext.BaseDirectory}）。");

        // 命令行参数集中解析（Core/Startup/CommandLineOptions.cs：纯逻辑，可单测）。
        var options = CommandLineOptions.Parse(args);
        _commandLine = options;
        if (options.Diagnostics)
        {
            _log.Info("诊断模式已开启：页面自检、帧率探测与 DevTools 会执行。");
        }

        _updateService = CreateUpdateService(options);
        _updateService.BeforeApply = PrepareForExit;

        // --update-now：命令行直接跑「检查 → 下载 → 应用更新」全流程（联调/自动化验证用）。
        // 与 --update-source <路径或URL> 配合使用，可以对着本地目录验证整条更新链路。
        if (options.UpdateNow)
        {
            _ = RunUpdateNowAsync();
            return;
        }

        var settingsStore = new SettingsStore(_paths.SettingsFile);
        _settingsStore = settingsStore;
        var firstRun = !File.Exists(_paths.SettingsFile);
        _appSettings = settingsStore.Load();

        _topology = new SimulatedDisplayTopology(new Win32DisplayTopology());
        _log.Info($"主屏 {_topology.Primary}；副屏 {string.Join(" / ", _topology.SecondaryScreens.Select(s => $"{s.DisplayName} {s.Rect}"))}。");

        // 副屏选择器：按用户选的 id 记忆，拔屏后自动回退第一块。
        _secondaryProvider = new SecondaryScreenProvider(_topology)
        {
            PreferredId = _appSettings.SecondaryScreenId,
        };
        _secondaryProvider.Fallback += (_, screen) =>
            _log.Warn($"选中的副屏已不可用，回退到：{screen.DisplayName} {screen.Rect}。");

        _pluginSettings = new PluginSettingsStore(_paths.PluginSettingsRoot);
        _secrets = new SecretStore(_paths.SecretsRoot);
        _startup = new StartupService();

        _pluginService = new PluginService(
            _paths.UserPluginsRoot,
            _paths.TempRoot,
            _settingsStore,
            _appSettings,
            _pluginSettings,
            PluginSources,
            message => _log?.Info(message),
            RefreshPlugins,
            _secrets,
            BuiltInPluginIds(),
            _paths.ExamplesPluginsRoot);

        // 插件目录缓存：桥调用不再每次扫盘（docs/design/15 §P1-1）。
        _pluginCatalog = new PluginCatalog(PluginSources, CreatePluginLoader);

        _bridge = new BridgeDispatcher(_log);
        _bridge.PermissionResolver = pluginId => ResolvePermissions(pluginId);
        new PluginBridge(
            _bridge,
            _pluginCatalog,
            _pluginSettings,
            _secrets,
            () => _appSettings.NetProxyEnabled,
            (type, payload) => _dashboard?.SendEvent(type, payload),
            SaveLayoutFromBridge,
            CancelLayoutFromBridge,
            ResetLayoutFromBridge,
            SaveLayoutEditorPrefsFromBridge,
            _log,
            () => _topology?.Primary.ToString() ?? string.Empty,
            () => _topology?.SecondaryScreens.Select(s => s.ToString()).ToArray() ?? Array.Empty<string>(),
            trayInfo: _trayInfo)
            .Register();

        _dashboard = new DashboardHost(_paths, CreatePluginLoader, _bridge, _log, Dispatcher, PluginSources, options.Diagnostics);
        _wallpaper = new WallpaperHost(_dashboard, _log);
        _wallpaper.Apply(ToWallpaperOptions(_appSettings));

        _container = new ScreenContainerWindow(_dashboard, () => _topology?.Primary ?? default);
        var surface = new ContainerSurface(
            // 取活的窗口引用：渲染目标死掉后整个窗口会被换新（docs/design/26）。
            () => _container!,
            () => _appSettings.DashboardColumns,
            () => _wallpaper?.RootFolder);

        var clipper = new Win32CursorClipper();

        // 光标度量：算出「光标图像会画到副屏上」的范围 → 保守模式下的内缩量（见 docs/design/14）。
        var cursorMetrics = new Win32CursorMetrics(DpiAt, message => _log.Info(message));

        // 「自动」模式：系统关着 MPO（光标由 DWM 合成，会被正确裁剪）→ 用精确模式（完美）；
        // 开着 MPO（硬件光标平面，跨屏会溢出）→ 用智能（接缝裁剪位图）。
        // 2026-11-29 真机验证通过（主体 + 角落可达两轮，docs/design/21 §七/§十）。
        if (CursorBoundaryModes.IsAuto(_appSettings.CursorBoundaryMode))
        {
            _appSettings.CursorBoundaryMode = MultiPlaneOverlayProbe.IsDisabled()
                ? CursorBoundaryModes.Exact
                : CursorBoundaryModes.Smart;

            _log.Info($"光标边界模式（自动）：{MultiPlaneOverlayProbe.Describe()} → 采用「{_appSettings.CursorBoundaryMode}」。");
        }

        // 接缝裁剪光标：智能模式下把系统光标位图在接缝侧裁透明（副屏边缘无碎片）。
        // 鼠标追踪器：钩子记未钳制的原始坐标，让裁剪对准用户真实意图。
        _seamClipper = new CursorSlotSwapper(message => _log.Warn(message));
        _mouseTracker = new MousePositionTracker(message => _log.Warn(message));
        _mouseTracker.Initialize();

        var engine = new CompatDisplayEngine(
            clipper,
            surface,
            message => _log.Warn(message),
            message => NotifyClipTampered(message),
            cursorMetrics,
            CursorBoundaryModes.IsConservative(_appSettings.CursorBoundaryMode),
            _seamClipper,
            CursorBoundaryModes.IsSmart(_appSettings.CursorBoundaryMode),
            _mouseTracker);
        _engine = engine;

        // 宿主应用：把第三方窗口托管到副屏（窗口守卫对它豁免）。
        _hostedApp = new HostedAppManager(new Win32HostedWindowService());

        var guard = new WindowGuard(
            _topology,
            new Win32WindowEnumerator(),
            new Win32WindowMover(message => _log.Info(message)),
            Environment.ProcessId,
            _hostedApp.IsExempt);
        var guardRunner = new WindowGuardRunner(guard, _log);

        var watchdogTimer = new SystemPeriodicTimer(() => _controller?.ReassertCursorClip());

        // 光标硬约束：裁剪被清掉时立刻补上、光标越界就拉回（16ms 一轮）。
        // 起因：Windows 切换前台窗口时会清掉裁剪矩形，只靠 250ms 看门狗，光标能跑到副屏上。
        var containmentTimer = new SystemPeriodicTimer(() => _controller?.ContainCursor());

        // 自动接管策略（记忆态 + 可选强制，docs/design/22）：意图持久化在 settings.json，
        // 所以这里写的是「写穿到设置文件」的回调，而不是内存字段。
        var autoPolicy = new TakeoverAutoPolicy(
            () => _appSettings.LastTakeoverIntent,
            intent =>
            {
                _appSettings.LastTakeoverIntent = intent;
                _settingsStore?.Save(_appSettings);
            },
            () => _appSettings.AutoTakeoverOnConnect);

        _controller = new TakeoverController(_topology, engine, watchdogTimer, guardRunner, _log, _secondaryProvider, containmentTimer, autoPolicy);
        _controller.StateChanged += (_, state) =>
        {
            UpdateTrayState(state);
            _inputWatcher?.Resync();
            ApplyHostedApp(state);
        };

        _controller.InputModeChanged += (_, mode) =>
            _dashboard.SendEvent("inputModeChanged", mode == InputMode.Unlocked ? "unlocked" : "locked");

        // 布局编辑模式：页面显示拖拽把手，工具条在副屏底部。
        _controller.LayoutEditModeChanged += (_, enabled) =>
        {
            _dashboard.SendEvent("layoutEditMode", LayoutEditModePayload(enabled));
            _tray?.SetLayoutEditModeState(enabled);
            _ = LogLayoutStateAsync(enabled);
        };

        _topology.Changed += OnTopologyChanged;
        WireContainerEvents(_container);
        _dashboard.DashboardReady += (_, _) =>
        {
            _wallpaper?.StartRotation();

            // 页面刚就绪：若此刻已在布局编辑模式，补发一次状态（页面可能错过了早先的事件）。
            if (_controller?.LayoutEditMode == true)
            {
                _dashboard.SendEvent("layoutEditMode", LayoutEditModePayload(true));
            }
        };

        // 前台窗口变化 → 立刻补回光标裁剪（Windows 切换前台窗口时会清掉裁剪矩形）。
        _foregroundWatcher = new ForegroundWatcher(() => _controller?.ReassertCursorClip());
        _foregroundWatcher.Start();

        // 过界手势：按住 Alt 解锁光标，松开裁回
        // 鼠标还按着时不裁回（否则用户的点击会落到主屏），见 InputModeWatcher 的说明。
        _inputWatcher = new InputModeWatcher(
            () => KeyboardState.IsAltDown,
            isPointerDown: () => KeyboardState.IsMouseDown);
        _inputWatcher.UnlockRequested += () => _controller.SetInputMode(InputMode.Unlocked);
        _inputWatcher.LockRequested += () => _controller.SetInputMode(InputMode.Locked);

        _tray = new TrayIconController(
            Path.Combine(AppContext.BaseDirectory, "tray.ico"),
            _trayInfo,
            () => _controller!.ToggleAsync(),
            () => _container!.ReloadDashboard(),
            ShowSettingsWindow,
            Shutdown,
            enabled => ApplySimulation(enabled),
            ImportPluginFromDialog,
            () => _appSettings.Scenes,
            () => _appSettings.ActiveSceneId,
            ApplyScene,
            OpenLogDirectory,
            () => _topology?.SecondaryScreens ?? Array.Empty<DisplayInfo>(),
            () => _appSettings.SecondaryScreenId,
            SelectSecondaryScreen,
            onLayoutEdit: ToggleLayoutEditMode,
            activeIconPath: Path.Combine(AppContext.BaseDirectory, "tray-active.ico"),
            log: message => _log?.Warn(message));

        RegisterHotkey(_appSettings.EmergencyHotkey);

        UpdateTrayState(_controller.State);

        // 托盘用量提示：正常模式下仪表盘不跑（WebView2 不创建）、插件 JS 不执行，
        // Token 用量由宿主侧用同一批密钥取数（docs/design/12「托盘用量提示」）。
        // 宿主取到的数据发布到**托盘信息区**（宿主能力，插件只提供内容，docs/archive/25）。
        _tokenTray = new TokenUsageTrayService(
            () => _pluginCatalog?.Find(TokenUsageTrayService.PluginId),
            () => _appSettings,
            _secrets!,
            message => _log?.Info(message),
            _trayInfo);
        RunInBackground(_tokenTray.RunAsync, "托盘用量轮询");

        // GDI 对象数看门狗：句柄泄漏打满 10000 个 GDI 对象时，托盘菜单会画不出来、
        // 窗口会变白板、最后进程崩（docs/design/28）。这里提前发现并告警。
        _gdiWatcher = new Diagnostics.GdiUsageWatcher(
            message => _log?.Warn(message),
            NotifyFromBackground);

        WritePluginManifest();
        WriteLayoutFile();

        // --scene <名称或id>：按场景拉起（开机自启参数 / 桌面快捷方式）。放在接管之前，先切内容再上屏。
        if (!string.IsNullOrWhiteSpace(options.Scene))
        {
            ApplyScene(options.Scene);
        }

        // 场景定时切换：启动先补一次（错过的时间点触发），之后 20s 一次轻量比对。
        _scheduleTimer = new System.Threading.Timer(
            _ => SafeCheckSchedule(),
            null,
            TimeSpan.FromSeconds(3),
            TimeSpan.FromSeconds(20));

        // z 序守护：容器被别的窗口盖住时重新置顶（3s 一次，只在真被盖住时才动作）。
        _zOrderTimer = new System.Threading.Timer(
            _ => SafeEnsureTopmost(),
            null,
            TimeSpan.FromSeconds(3),
            TimeSpan.FromSeconds(3));

        // 首次运行：没有 settings.json = 全新安装，弹欢迎引导（只出现一次）。
        if (firstRun)
        {
            _log.Info("首次运行：显示欢迎引导。");
            ShowWelcome();
        }

        if (options.DevSimulation)
        {
            // --dev-sim [n]：n = 模拟副屏数量（默认 1），用于验证多副屏选择器。
            // --dev-sim-side <摆位>：right / left / top / bottom / 四角斜接，验证任意拼接方向。
            ApplySimulation(true, options.DevSimulationCount, options.DevSimulationSide);
        }

        if (options.Takeover)
        {
            RunInBackground(EnterTakeoverAsync, "启动即接管");
        }

        // --edit-layout：启动后直接进入「编辑副屏布局」模式（调试 / 自动化验证用）。
        if (options.EditLayout)
        {
            RunInBackground(EnterLayoutEditAsync, "启动即进入布局编辑");
        }

        if (options.DevPreview)
        {
            RunInBackground(ShowDevPreviewAsync, "开发预览窗口");
        }

        if (options.UsagePreview)
        {
            // --tray-preview：把最终托盘提示文字打到日志（排版目检用，不接管）。
            _tray?.EnableTrayPreview();
        }

        // 启动对账（before = null）：按记忆意图 / 强制开关决定要不要一上来就自动接管
        // （「开机插着屏且上次是接管态」也自动接管，语义见 docs/design/22）。
        RunInBackground(() => ReconcileTopologyAsync("启动对账"), "启动拓扑对账");

        if (options.OpenSettings)
        {
            ShowSettingsWindow();
        }
    }

    /// <summary>某个坐标所在显示器的 DPI（取不到按 96 处理）。</summary>
    private int DpiAt(int x, int y)
    {
        var screens = _topology?.Screens;
        if (screens is null)
        {
            return 96;
        }

        foreach (var screen in screens)
        {
            var rect = screen.Rect;
            if (x >= rect.X && x < rect.Right && y >= rect.Y && y < rect.Bottom)
            {
                return screen.Dpi > 0 ? screen.Dpi : 96;
            }
        }

        return 96;
    }

    /// <summary>
    /// 创建更新服务。
    /// 默认走 GitHub 仓库；<c>--update-source &lt;路径或URL&gt;</c> 可临时指向本地目录 / 自建源，
    /// 用于不依赖 GitHub 的联调（见 docs/design/11-auto-update.md）。
    /// </summary>
    private VelopackUpdateService CreateUpdateService(CommandLineOptions options)
    {
        Core.Diagnostics.IAppLog log = _log ?? (Core.Diagnostics.IAppLog)new Core.Diagnostics.ConsoleAppLog();
        var source = options.UpdateSource;
        if (!string.IsNullOrWhiteSpace(source))
        {
            log.Info($"使用自定义更新源：{source}");
            return VelopackUpdateService.ForFeed(source, log);
        }

        return VelopackUpdateService.ForGitHubRepository(UpdateConfiguration.Repository, log);
    }

    /// <summary>
    /// 命令行跑一遍完整更新流程（检查 → 下载 → 应用并重启），全程写日志。
    /// </summary>
    /// <remarks>
    /// **跑完必须退出进程**。这个模式没有托盘图标，如果它活着就一直占着单实例互斥体，
    /// 之后用户点图标启动 → 新实例发现已有实例 → 直接退出 → 表现为「点击后无反应」。
    /// 真机事故：2026-11-28 更新测试用 <c>--update-now</c> 后网络失败，进程没退，
    /// 本机 ScreenMate 从此点不开。
    /// </remarks>
    private async Task RunUpdateNowAsync()
    {
        var service = _updateService;
        if (service is null)
        {
            return;
        }

        var exitCode = 0;
        try
        {
            var check = await service.CheckAsync();
            _log?.Info($"[自更新] 检查：{check.Stage} / {check.Message}");
            if (check.Stage != UpdateStage.UpdateAvailable)
            {
                exitCode = check.Stage == UpdateStage.Failed ? 1 : 0;
                return;
            }

            var progress = new Progress<int>(percent => _log?.Info($"[自更新] 下载进度 {percent}%"));
            var download = await service.DownloadAsync(progress);
            _log?.Info($"[自更新] 下载：{download.Stage} / {download.Message}");
            if (download.Stage != UpdateStage.ReadyToInstall)
            {
                exitCode = 1;
                return;
            }

            _log?.Info("[自更新] 应用更新并重启。");
            service.ApplyAndRestart();
        }
        catch (Exception ex)
        {
            _log?.Error("[自更新] 失败", ex);
            exitCode = 1;
        }
        finally
        {
            _log?.Info("[自更新] 命令行模式结束，退出进程（释放单实例互斥体）。");
            try
            {
                PrepareForExit();
            }
            catch (Exception ex)
            {
                _log?.Warn($"[自更新] 退出前清理失败：{ex.Message}");
            }

            Environment.Exit(exitCode);
        }
    }

    /// <summary>开发：开关「模拟副屏」（无外接屏时调试接管链路）。</summary>
    private void ApplySimulation(bool enabled, int screenCount = 1, string side = Core.Display.SimulatedDisplayTopology.DefaultSide)
    {
        var topology = _topology;
        if (topology is null)
        {
            return;
        }

        // 开启：先插上模拟屏，再把容器切到预览形态并落在「当前选中的那块」模拟屏上。
        // 关闭：先把容器切回全屏形态，再拔模拟屏（否则容器会停留在预览状态）。
        if (enabled)
        {
            topology.SetSimulation(true, screenCount, side);
            _container?.SetPreviewMode(true, SelectedSecondaryRect(topology));
        }
        else
        {
            _container?.SetPreviewMode(false, topology.SimulatedSecondary);
            topology.SetSimulation(false, screenCount, side);
        }

        _tray?.SetSimulationState(enabled);
        _log?.Info(enabled
            ? $"开发模拟副屏已开启（{screenCount} 块）：{topology.SimulatedSecondary}（容器切窗口化预览）。"
            : "开发模拟副屏已关闭。");
    }

    /// <summary>当前选中的副屏矩形（优先用选择器；没有则回退到第一块副屏）。</summary>
    private ScreenRect SelectedSecondaryRect(IDisplayTopology topology)
    {
        var selected = _secondaryProvider?.Current;
        if (selected is not null)
        {
            return selected.Rect;
        }

        var first = topology.SecondaryScreens.FirstOrDefault();
        return first?.Rect ?? default;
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
            _devPreviewShown = true;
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

        if (_controller.IsActive)
        {
            _tray?.Notify("ScreenMate", "接管模式已在运行。");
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

    /// <summary>启动后进入布局编辑模式（先接管，再解锁光标）。</summary>
    private async Task EnterLayoutEditAsync()
    {
        if (_controller is null)
        {
            return;
        }

        if (!_controller.IsActive)
        {
            await _controller.EnterAsync();
        }

        SetLayoutEditMode(true);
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
        ApplySettings(_appSettings, _appSettings);
        _log?.Info($"已切换场景：{scene.Name}（插件 {string.Join(", ", _appSettings.PluginOrder)}）。");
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
        _pluginCatalog?.Invalidate();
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

    /// <summary>内置插件 id 清单（用户插件不得同名覆盖）。</summary>
    private IEnumerable<string> BuiltInPluginIds()
    {
        if (_paths is null || !Directory.Exists(_paths.BuiltInPluginsRoot))
        {
            return Array.Empty<string>();
        }

        return Directory.EnumerateDirectories(_paths.BuiltInPluginsRoot)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrEmpty(name))
            .Select(name => name!)
            .ToList();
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

    /// <summary>布局编辑模式变化后跑一次页面自检（看页面是不是真的进入了编辑态）。</summary>
    private async Task LogLayoutStateAsync(bool enabled)
    {
        // 诊断模式才跑自检（否则页面侧没有可观测信息，只能得到「未开启」）。
        if (_commandLine?.Diagnostics != true)
        {
            return;
        }

        try
        {
            await Task.Delay(2500);

            var dashboard = _dashboard;
            if (dashboard is null)
            {
                return;
            }

            var report = await dashboard.RunSelfCheckAsync();
            _log?.Info($"布局编辑模式 {(enabled ? "开启" : "关闭")}，页面状态：{report}");
        }
        catch (Exception ex)
        {
            _log?.Warn($"布局状态自检失败：{ex.Message}");
        }
    }

    /// <summary>重写布局文件（页面下次加载 / 退出编辑模式时读取）。</summary>
    private void WriteLayoutFile()
        => _dashboard?.WriteLayout(_appSettings.LayoutMode, _appSettings.Layout);

    /// <summary>当前启用的插件 id（按副屏显示顺序；场景快照用）。</summary>
    private List<string> EnabledPluginIdsInUiOrder()
    {
        var installed = _pluginService?.ListAll().Select(p => p.Id).ToList() ?? new List<string>();
        var order = _appSettings.PluginOrder;
        var disabled = new HashSet<string>(_appSettings.DisabledPlugins, StringComparer.OrdinalIgnoreCase);

        return installed
            .OrderBy(id =>
            {
                var index = order.FindIndex(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
                return index < 0 ? int.MaxValue : index;
            })
            .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
            .Where(id => !disabled.Contains(id))
            .ToList();
    }

    /// <summary>托盘：进入 / 退出「编辑副屏布局」模式。</summary>
    private void ToggleLayoutEditMode()
        => SetLayoutEditMode(!(_controller?.LayoutEditMode ?? false));

    /// <summary>
    /// 进入 / 退出布局编辑模式。
    /// 编辑副屏布局必须能操作副屏，而接管模式下光标被裁在主屏 → 编辑期间挂起裁剪
    /// （见 docs/design/13-cursor-boundary-and-layout.md）。
    /// </summary>
    private void SetLayoutEditMode(bool enabled)
    {
        var controller = _controller;
        if (controller is null)
        {
            return;
        }

        if (enabled && !controller.IsActive)
        {
            _tray?.Notify("ScreenMate", "请先启用接管模式，再编辑副屏布局。");
            return;
        }

        controller.SetLayoutEditMode(enabled);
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
                // 用同一个 SettingsStore 实例（锁是实例级的，两个实例会绕开互斥）。
                Settings = _appSettings,
                PluginService = _pluginService,
                PluginTemplatePath = _paths.PluginTemplateRoot,
                LogDirectory = _paths.LogDirectory,
                PluginStore = _pluginSettings,
                Secrets = _secrets!,
                Startup = _startup,
                ExecutablePath = Environment.ProcessPath ?? AppContext.BaseDirectory,
                SecondaryScreens = () => _topology?.SecondaryScreens ?? Array.Empty<DisplayInfo>(),
                CaptureForegroundWindow = CaptureForegroundWindow,
                Update = _updateService ?? VelopackUpdateService.ForGitHubRepository(UpdateConfiguration.Repository, new Core.Diagnostics.ConsoleAppLog()),
                OnSaved = (before, after) => ApplySettings(before, after),
                SettingsSaver = new SettingsSaveService(_settingsStore!),
                EditLayout = () => SetLayoutEditMode(true),
                EnabledPluginIds = () => EnabledPluginIdsInUiOrder(),
                CloseWindow = () => _settingsWindow?.Close(),
            };

            _settingsWindow = new SettingsWindow(context);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }

        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    /// <summary>托盘：切换接管的副屏（多副屏时的快捷入口）。</summary>
    private void SelectSecondaryScreen(string id)
    {
        if (_settingsStore is null)
        {
            return;
        }

        _appSettings.SecondaryScreenId = id;
        _settingsStore.Save(_appSettings);

        if (_secondaryProvider is not null)
        {
            _secondaryProvider.PreferredId = id;
        }

        _log?.Info($"已选择接管副屏：{id}。");
        _tray?.Notify("ScreenMate", "已切换接管副屏。");
        RestartTakeoverForScreenChange();
    }

    /// <summary>设置保存后的生效：热键重注册 + 壁纸重载 + 仪表盘重载。</summary>
    /// <summary>
    /// 应用新设置。
    /// </summary>
    /// <param name="before">保存前的生效设置（<strong>内容必须还是旧值</strong>，用于算「改了什么」）。</param>
    /// <param name="after">保存后的新设置（草稿）。</param>
    private void ApplySettings(AppSettings before, AppSettings after)
    {
        // 先算变更计划（必须在把草稿拷回生效值之前算，否则 before 已经是新值了）。
        var plan = SettingsChangePlanner.Compare(before, after);

        // 把草稿的值拷回生效设置（不换引用：组合根启动时把这份设置的引用交给了别的组件）。
        AppSettingsClone.CopyInto(after, _appSettings);
        var settings = _appSettings;

        _log?.Info($"设置已保存：列数 {settings.DashboardColumns}，手势 {settings.GestureModifier}，热键 {settings.EmergencyHotkey}，壁纸「{settings.WallpaperPath}」。");

        // 副屏选择变化 → 选择器立即生效；若正在接管，需要重新定位容器。
        if (_secondaryProvider is not null)
        {
            _secondaryProvider.PreferredId = settings.SecondaryScreenId;
        }

        RegisterHotkey(settings.EmergencyHotkey);
        _wallpaper?.Apply(ToWallpaperOptions(settings));
        _engine?.SetConservativeBoundary(CursorBoundaryModes.IsConservative(settings.CursorBoundaryMode));
        _engine?.SetSmartBoundary(CursorBoundaryModes.IsSmart(settings.CursorBoundaryMode));
        _pluginCatalog?.Invalidate();

        // 插件设置（托盘显示开关 / 刷新间隔）刚变过：让托盘用量立即重取，不等刷新间隔。
        _tokenTray?.Kick();
        WritePluginManifest();
        WriteLayoutFile();
        _dashboard?.ApplyColumns(settings.DashboardColumns);
        _container?.ReloadDashboard();

        if (plan.RequiresTakeoverRestart)
        {
            RestartTakeoverForScreenChange();
        }

        // 任何生效动作 = 用户意图：快照当前调度触发键，定时规则在下个规则时间点前不抢回。
        SyncScheduleTrigger();
    }

    /// <summary>换副屏时重新接管（退出 → 进入），让容器落到新副屏上。</summary>
    private void RestartTakeoverForScreenChange()
    {
        var controller = _controller;
        var topology = _topology;

        // 开发模拟模式下，容器预览也要跟着换到新选中的模拟屏。
        if (topology is { SimulationEnabled: true })
        {
            _container?.SetPreviewMode(true, SelectedSecondaryRect(topology));
        }

        if (controller is null || !controller.IsActive)
        {
            return;
        }

        _log?.Info("副屏选择已变更，重新接管。");
        RunInBackground(
            async () =>
            {
                await controller.ExitAsync();
                await controller.EnterAsync();
            },
            "换副屏后重新接管");
    }

    /// <summary>捕获当前前台窗口（设置页「捕获当前窗口」用）。</summary>
    private (string ProcessName, string Title)? CaptureForegroundWindow()
    {
        try
        {
            var foreground = new Win32HostedWindowService().GetForeground();
            if (foreground is null || string.IsNullOrWhiteSpace(foreground.Value.ProcessName))
            {
                return null;
            }

            return (foreground.Value.ProcessName, foreground.Value.Title);
        }
        catch (Exception ex)
        {
            _log?.Warn($"捕获前台窗口失败：{ex.Message}");
            return null;
        }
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
    /// z 序守护：容器被别的窗口盖住 → 重新置顶，并把托管窗口再提一次（否则会被容器盖住）。
    /// </summary>
    private void SafeEnsureTopmost()
    {
        try
        {
            if (_controller?.IsActive != true)
            {
                return;
            }

            var raised = _container?.EnsureTopmost(handle => _hostedApp?.IsExempt(handle) == true) == true;
            if (raised)
            {
                _log?.Info("副屏容器被其他窗口盖住，已重新置顶。");
                _hostedApp?.RaiseTop();
            }
        }
        catch (Exception ex)
        {
            _log?.Error("z 序守护失败。", ex);
        }
    }

    /// <summary>
    /// 光标裁剪被外部程序改写/解除 → 一次性托盘提示（安全相关，必须让用户看见；
    /// 引擎侧已自动恢复裁剪，并做了节流）。
    /// </summary>
    private void NotifyClipTampered(string message)
    {
        if (_clipTamperNotified)
        {
            return;
        }

        _clipTamperNotified = true;
        _tray?.Notify("ScreenMate", $"{message}（若频繁发生，可能是某个程序在接管鼠标）");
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
        var log = _log;
        if (topology is null || log is null)
        {
            return;
        }

        log.Info($"显示器拓扑变化：主屏 {topology.Primary}；副屏 {string.Join(" / ", topology.SecondaryScreens)}。");

        // 副屏没了 → 立即对账（残留要抢在 Windows 把副屏窗口搬到主屏之前撤掉）；
        // 其它变化（插屏 / 换主屏 / 改分辨率）→ 去抖 400ms：dock 插拔会连发多次拓扑事件，等枚举稳定。
        if (_secondaryProvider?.Current is null)
        {
            _topologyDebounce?.Stop();
            RunInBackground(() => ReconcileTopologyAsync("副屏断开"), "拓扑对账（副屏断开）");
            return;
        }

        _topologyDebounce ??= CreateTopologyDebounce();
        _topologyDebounce.Stop();
        _topologyDebounce.Start();
    }

    /// <summary>拓扑变化去抖定时器（400ms 内的连续事件合并成一次对账）。</summary>
    private System.Windows.Threading.DispatcherTimer CreateTopologyDebounce()
    {
        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(400),
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            RunInBackground(() => ReconcileTopologyAsync("拓扑变化"), "拓扑对账");
        };
        return timer;
    }

    /// <summary>
    /// 拓扑对账（热插拔 / 换主屏 / 改分辨率 / 电源恢复 / 启动的统一入口）。
    /// 决策在 Core（<see cref="TopologyChangePlanner" /> + TakeoverController.ReconcileTopologyAsync），
    /// 这里只接线：维护快照、弹托盘提示、补回开发预览窗。
    /// </summary>
    private async Task ReconcileTopologyAsync(string trigger)
    {
        var topology = _topology;
        var controller = _controller;
        if (topology is null || controller is null)
        {
            return;
        }

        var before = _lastTopologySnapshot;
        var after = TopologySnapshot.Capture(topology, _secondaryProvider);
        _lastTopologySnapshot = after;

        var result = await controller.ReconcileTopologyAsync(before, after);
        _log?.Info($"拓扑对账完成（{trigger}）：{result.Plan.Reason}"
            + (result.Success ? "。" : $"，失败：{result.Error}"));

        if (result.Degraded)
        {
            _tray?.Notify("ScreenMate", "副屏已断开，接管已退出。插回后按设置自动恢复。");
        }
        else if (result.AutoEntered)
        {
            _tray?.Notify("ScreenMate", "已自动接管副屏。");
        }
        else if (!result.Success)
        {
            _tray?.Notify("ScreenMate", $"显示器拓扑变化，接管已退出：{result.Error}");
        }

        // --dev-preview 的预览窗会被「无条件清理」撤掉，这里补回来（开发工具，非用户路径）。
        if (_devPreviewShown && result.Plan.ForceCleanup)
        {
            RunInBackground(ShowDevPreviewAsync, "恢复开发预览窗口");
        }
    }

    /// <summary>息屏/睡眠恢复：重新定位容器并重申光标裁剪。</summary>
    private void HandlePowerResumed()
    {
        _log?.Info("系统从息屏/睡眠恢复，重新定位副屏容器。");
        _topology?.Refresh();
        _container?.ReapplyPlacement();
        _controller?.ReassertCursorClip();

        // 容器重新置顶会盖住宿主窗口，需要把它再提一次。
        if (_hostedApp?.IsAttached == true)
        {
            _hostedApp.RaiseTop();
        }
    }

    /// <summary>
    /// 接管状态变化时处理宿主应用窗口：
    /// 进入接管 → 把匹配的第三方窗口托管到副屏；离开接管 → 还原到原位置。
    /// </summary>
    private void ApplyHostedApp(TakeoverState state)
    {
        var hosted = _hostedApp;
        var container = _container;
        if (hosted is null || container is null)
        {
            return;
        }

        if (state != TakeoverState.TakeoverActive)
        {
            if (hosted.IsAttached)
            {
                hosted.Detach();
                _log?.Info("已把托管窗口还原到原位置。");
            }

            return;
        }

        // 目标矩形用容器的实际屏幕区域：正常模式 = 整块副屏；开发预览模式 = 预览窗位置（这样能看见）。
        var surface = container.SurfaceRect;
        if (surface.IsEmpty)
        {
            return;
        }

        var matched = hosted.Attach(_appSettings.HostedApp, surface);
        if (matched is not null)
        {
            _log?.Info($"已托管窗口「{matched.Value.Title}」（{matched.Value.ProcessName}）→ {surface}。");
        }
    }

    /// <summary>查插件声明的权限（桥调用按权限校验）。走插件目录缓存，不重复扫盘。</summary>
    private IReadOnlyList<string> ResolvePermissions(string? pluginId)
    {
        if (string.IsNullOrEmpty(pluginId))
        {
            return Array.Empty<string>();
        }

        var descriptor = _pluginCatalog?.Find(pluginId);
        return descriptor?.Permissions ?? Array.Empty<string>();
    }

    // ---- 副屏布局：页面回传 → 宿主落盘 -------------------------------------------

    /// <summary>页面保存布局：写成自由布局 → 落盘 → 重写 layout.json → 退出编辑模式。</summary>
    private void SaveLayoutFromBridge(IReadOnlyList<LayoutItem> items)
    {
        _appSettings.LayoutMode = LayoutModes.Free;
        _appSettings.Layout = items.ToList();
        _settingsStore?.Save(_appSettings);
        WriteLayoutFile();
        SetLayoutEditMode(false);
    }

    /// <summary>页面保存编辑辅助偏好（网格显隐/吸附/密度）：只落设置，不影响布局数据。</summary>
    private void SaveLayoutEditorPrefsFromBridge(LayoutEditorPrefs prefs)
    {
        _appSettings.LayoutEditor = prefs;
        _settingsStore?.Save(_appSettings);
    }

    /// <summary>布局编辑模式事件载荷：附带编辑辅助偏好（页面工具条的初始状态）。</summary>
    private object LayoutEditModePayload(bool enabled)
    {
        var prefs = _appSettings.LayoutEditor ??= new LayoutEditorPrefs();
        return new
        {
            enabled,
            prefs = new
            {
                gridVisible = prefs.GridVisible,
                snapEnabled = prefs.SnapEnabled,
                density = LayoutEditorPrefs.NormalizeDensity(prefs.Density),
            },
        };
    }

    /// <summary>页面取消编辑：退出编辑模式（布局保持原样）。</summary>
    private void CancelLayoutFromBridge()
        => SetLayoutEditMode(false);

    /// <summary>页面重置布局：回到固定网格。</summary>
    private void ResetLayoutFromBridge()
    {
        _appSettings.LayoutMode = LayoutModes.Grid;
        _appSettings.Layout = new List<LayoutItem>();
        _settingsStore?.Save(_appSettings);
        WriteLayoutFile();
        SetLayoutEditMode(false);
    }

}
