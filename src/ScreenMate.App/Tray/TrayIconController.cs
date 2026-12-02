using System.Drawing;
using System.Windows.Forms;
using ScreenMate.App.Interop;
using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Tray;
using ScreenMate.Core.Usage;

namespace ScreenMate.App.Tray;

/// <summary>
/// 托盘图标：左键切换接管/正常，右键菜单（接管、重新加载、导入插件、设置、场景、退出）。
/// 「场景」子菜单在每次打开菜单时重建，永远反映最新场景列表。
///
/// <para><b>托盘信息区</b>（docs/design/25）：悬停托盘图标 → 弹出宿主的信息区窗口，
/// 内容由插件/宿主往 <see cref="TrayInfoService"/> 里发布；本类只管
/// <b>什么时候弹、弹在哪、什么时候收</b>。</para>
///
/// <para>三条硬规矩（都是踩过的坑）：
/// <list type="bullet">
/// <item>悬停 <b>500ms</b> 才弹（跟系统气泡一个节奏，鼠标扫过不弹）；</item>
/// <item><b>右键菜单打开期间不弹</b>（v1.7.1 的浮窗会盖住菜单，菜单点不动）；</item>
/// <item>浮窗底边贴在<b>容器顶边 - 4 DIP</b>（容器 = 任务栏 / 溢出浮层面板），与系统气泡对齐。</item>
/// </list></para>
/// </summary>
public sealed class TrayIconController : IDisposable
{
    /// <summary>悬停多久才弹信息区（与系统气泡节奏一致）。</summary>
    private static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(500);

    private readonly NotifyIcon _notifyIcon;
    private readonly Icon? _idleIcon;
    private readonly Icon? _activeIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _takeoverItem;
    private readonly ToolStripMenuItem _reloadItem;
    private readonly ToolStripMenuItem _layoutEditItem;
    private readonly ToolStripMenuItem _importItem;
    private readonly ToolStripMenuItem _settingsItem;
    private readonly ToolStripMenuItem _simulationItem;
    private readonly ToolStripMenuItem _exitItem;
    private readonly Func<Task> _onToggle;
    private readonly Action _onReload;
    private readonly Action _onSettings;
    private readonly Action _onExit;
    private readonly Action<bool>? _onSimulationChanged;
    private readonly Action? _onImportPlugin;
    private readonly Func<IReadOnlyList<Scene>>? _sceneProvider;
    private readonly Func<string>? _activeSceneId;
    private readonly Action<string>? _onSceneSelected;
    private readonly Action? _onOpenLogDirectory;
    private readonly ToolStripMenuItem _logItem;
    private readonly Func<IReadOnlyList<DisplayInfo>>? _displayProvider;
    private readonly Func<string>? _selectedDisplayId;
    private readonly Action<string>? _onDisplaySelected;
    private readonly Action? _onLayoutEdit;

    /// <summary>日志（诊断用；可空）。</summary>
    private readonly Action<string>? _log;

    /// <summary>托盘信息区（宿主所有；插件往这里发布内容）。</summary>
    private readonly TrayInfoService _trayInfo;

    /// <summary>UI 线程调度器（发布方可能在后台线程 → 要切回来）。</summary>
    private readonly System.Windows.Threading.Dispatcher _dispatcher;

    /// <summary>托盘提示的第一行（模式行）。</summary>
    private string _tooltipMode = "ScreenMate";

    /// <summary>自绘的信息区窗口（第一次需要时才创建，避免拖慢启动）。</summary>
    private TrayInfoWindow? _infoWindow;

    /// <summary>悬停轮询：托盘图标的悬停事件在溢出区不触发（见 TrayIconLocator），只能轮询光标位置。</summary>
    private readonly System.Windows.Threading.DispatcherTimer _hoverTimer;

    /// <summary>悬停判定（纯逻辑，在 Core，可单测）。</summary>
    private readonly TrayHoverDetector _hoverDetector = new();

    /// <summary>托盘图标矩形的缓存（UIA 查询在后台线程跑，结果放这里）。</summary>
    private readonly object _iconRectGate = new();

    private NativeMethods.RECT _iconRect;

    private bool _iconRectValid;

    private DateTimeOffset _iconRectAt;

    /// <summary>后台 UIA 查询是否正在跑。</summary>
    private bool _iconLookupRunning;

    /// <summary>当前这轮查询的开始时刻（TickCount64）。</summary>
    private long _iconLookupStartedAt;

    /// <summary>查询代次（用来识别「旧查询回来时别覆盖新状态」）。</summary>
    private long _iconLookupGeneration;

    /// <summary>查询卡死后暂停发起新查询到什么时候（TickCount64）。</summary>
    private long _iconLookupPausedUntil;

    /// <summary>图标矩形缓存的最长使用时长（超过就重新查）。</summary>
    private static readonly TimeSpan IconRectCacheAge = TimeSpan.FromMilliseconds(700);

    /// <summary>查询超过这么久没回来就当它卡死了。</summary>
    private const long StuckLookupMs = 15_000;

    /// <summary>查询卡死后，暂停发起新查询的时长。</summary>
    private const long StuckLookupCooldownMs = 30_000;

    /// <summary>预览模式（--tray-preview）：信息区摆在屏幕中央、不自动隐藏。</summary>
    private bool _trayPreview;

    /// <summary>上次写进托盘的完整提示文字（没变化就别反复 Shell_NotifyIcon）。</summary>
    private string _lastTooltip = "ScreenMate";

    public TrayIconController(
        string iconPath,
        TrayInfoService trayInfo,
        Func<Task> onToggle,
        Action onReload,
        Action onSettings,
        Action onExit,
        Action<bool>? onSimulationChanged = null,
        Action? onImportPlugin = null,
        Func<IReadOnlyList<Scene>>? sceneProvider = null,
        Func<string>? activeSceneId = null,
        Action<string>? onSceneSelected = null,
        Action? onOpenLogDirectory = null,
        Func<IReadOnlyList<DisplayInfo>>? displayProvider = null,
        Func<string>? selectedDisplayId = null,
        Action<string>? onDisplaySelected = null,
        string? activeIconPath = null,
        Action? onLayoutEdit = null,
        Action<string>? log = null)
    {
        _trayInfo = trayInfo;
        _log = log;
        _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _onToggle = onToggle;
        _onReload = onReload;
        _onSettings = onSettings;
        _onExit = onExit;
        _onSimulationChanged = onSimulationChanged;
        _onImportPlugin = onImportPlugin;
        _sceneProvider = sceneProvider;
        _activeSceneId = activeSceneId;
        _onSceneSelected = onSceneSelected;
        _onOpenLogDirectory = onOpenLogDirectory;
        _displayProvider = displayProvider;
        _selectedDisplayId = selectedDisplayId;
        _onDisplaySelected = onDisplaySelected;
        _onLayoutEdit = onLayoutEdit;

        _takeoverItem = new ToolStripMenuItem("接管模式（副屏专用）")
        {
            CheckOnClick = false,
        };
        _takeoverItem.Click += (_, _) => Guard("托盘菜单：接管模式", () => _ = SafeToggleAsync());

        _reloadItem = new ToolStripMenuItem("重新加载副屏内容");
        _reloadItem.Click += (_, _) => Guard("托盘菜单：重新加载副屏内容", _onReload);

        _layoutEditItem = new ToolStripMenuItem("编辑副屏布局…")
        {
            CheckOnClick = false,
        };
        _layoutEditItem.Click += (_, _) => Guard("托盘菜单：编辑副屏布局", () => _onLayoutEdit?.Invoke());

        _importItem = new ToolStripMenuItem("导入插件…");
        _importItem.Click += (_, _) => Guard("托盘菜单：导入插件", () => _onImportPlugin?.Invoke());

        _settingsItem = new ToolStripMenuItem("设置…");
        _settingsItem.Click += (_, _) => Guard("托盘菜单：设置", _onSettings);

        _logItem = new ToolStripMenuItem("打开日志目录");
        _logItem.Click += (_, _) => Guard("托盘菜单：打开日志目录", () => _onOpenLogDirectory?.Invoke());

        _simulationItem = new ToolStripMenuItem("开发：模拟副屏（无外接屏调试）")
        {
            CheckOnClick = true,
        };
        _simulationItem.Click += (_, _) => Guard("托盘菜单：模拟副屏", () => _onSimulationChanged?.Invoke(_simulationItem.Checked));

        _exitItem = new ToolStripMenuItem("退出 ScreenMate");
        _exitItem.Click += (_, _) => Guard("托盘菜单：退出", _onExit);

        _menu = new ContextMenuStrip();
        _menu.Opening += (_, _) => Guard("托盘菜单：重建", RebuildMenu);
        RebuildMenu();

        _notifyIcon = new NotifyIcon
        {
            Icon = LoadIcon(iconPath),
            Text = "ScreenMate",
            Visible = true,
            ContextMenuStrip = _menu,
        };

        // 接管态图标（与正常态一眼能分开）：正常 = 空心主屏，接管 = 实心高亮主屏。
        _idleIcon = LoadIcon(iconPath);
        _activeIcon = activeIconPath is null ? null : LoadIcon(activeIconPath);
        if (_activeIcon is not null)
        {
            _notifyIcon.Icon = _idleIcon;
        }

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                Guard("托盘图标：左键切换接管", () => _ = SafeToggleAsync());
            }
        };

        // 悬停托盘图标 → 弹出信息区（系统提示里不再放内容，两份信息会重叠）。
        _hoverTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250),
        };
        _hoverTimer.Tick += OnHoverTick;
        _hoverTimer.Start();

        // 菜单打开时收信息区；菜单可见期间也不再弹（否则浮窗盖住菜单，菜单点不动）。
        _menu.Opening += (_, _) => Guard("托盘菜单：收起信息区", CloseInfoWindow);

        // 插件/宿主发布了新内容 → 刷新已打开的信息区。
        _trayInfo.Changed += OnTrayInfoChanged;
    }

    /// <summary>重建右键菜单（场景列表可能随时变化，每次打开菜单时拉最新）。</summary>
    private void RebuildMenu()
    {
        _menu.Items.Clear();
        _menu.Items.Add(_takeoverItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_reloadItem);
        _menu.Items.Add(_layoutEditItem);
        _menu.Items.Add(_importItem);
        _menu.Items.Add(_settingsItem);
        _menu.Items.Add(_logItem);

        var scenes = _sceneProvider?.Invoke() ?? Array.Empty<Scene>();
        if (scenes.Count > 0)
        {
            var active = _activeSceneId?.Invoke() ?? string.Empty;
            var sceneMenu = new ToolStripMenuItem("场景");

            foreach (var scene in scenes)
            {
                var id = scene.Id;
                var item = new ToolStripMenuItem(scene.Name)
                {
                    Checked = string.Equals(id, active, StringComparison.OrdinalIgnoreCase),
                };
                item.Click += (_, _) => _onSceneSelected?.Invoke(id);
                sceneMenu.DropDownItems.Add(item);
            }

            _menu.Items.Add(sceneMenu);
        }

        var displays = _displayProvider?.Invoke() ?? Array.Empty<DisplayInfo>();
        if (displays.Count > 1)
        {
            var selected = _selectedDisplayId?.Invoke() ?? string.Empty;
            var displayMenu = new ToolStripMenuItem("接管副屏");

            foreach (var display in displays)
            {
                var id = display.Id;
                var item = new ToolStripMenuItem(display.Label)
                {
                    Checked = string.Equals(id, selected, StringComparison.OrdinalIgnoreCase),
                };
                item.Click += (_, _) => _onDisplaySelected?.Invoke(id);
                displayMenu.DropDownItems.Add(item);
            }

            _menu.Items.Add(displayMenu);
        }

        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_simulationItem);
        _menu.Items.Add(_exitItem);
    }

    /// <summary>更新托盘菜单的勾选状态与提示文字。</summary>
    public void SetTakeoverState(bool active, string detail)
    {
        _takeoverItem.Text = active ? "接管模式（已启用）" : "接管模式（副屏专用）";
        _takeoverItem.Checked = active;
        _tooltipMode = detail;
        UpdateTooltip();

        // 模式变了 → 信息区内容（标题行）要跟着变，先收起来避免显示旧模式。
        CloseInfoWindow();

        // 切换托盘图标（接管态一眼可辨）。
        if (_activeIcon is not null)
        {
            _notifyIcon.Icon = active ? _activeIcon : _idleIcon;
        }
    }

    /// <summary>信息区内容变了 → 刷新窗口（开着的时候）与托盘提示。</summary>
    private void OnTrayInfoChanged()
    {
        // 发布方可能是后台取数线程（TokenUsage 的轮询）→ WPF/WinForms 对象只能在 UI 线程碰，
        // 这里必须切回 UI 线程（AGENTS.md：跨线程异常会变成「功能默默不生效」）。
        if (_dispatcher.CheckAccess())
        {
            ApplyTrayInfoChange();
            return;
        }

        _dispatcher.BeginInvoke(new Action(ApplyTrayInfoChange));
    }

    private void ApplyTrayInfoChange()
    {
        UpdateTooltip();

        if (_infoWindow is not null)
        {
            _infoWindow.SetContent(_tooltipMode, _trayInfo.Snapshot());
        }

        if (_trayPreview)
        {
            ShowTrayPreview();
        }
    }

    /// <summary>预览模式：把信息区摆在屏幕中央（--tray-preview），有真实数据用真实的，没数据用样例。</summary>
    public void EnableTrayPreview()
    {
        _trayPreview = true;
        ShowTrayPreview();
    }

    private void ShowTrayPreview()
    {
        try
        {
            _infoWindow ??= new TrayInfoWindow();
            var sections = _trayInfo.Snapshot();
            _infoWindow.SetContent(
                _tooltipMode,
                sections.Count > 0 ? sections : SampleSections());
            _infoWindow.ShowPreview();
        }
        catch (Exception)
        {
            // 预览失败不影响主流程。
        }
    }

    /// <summary>没有真实数据时的样例分区（只给预览用，排版效果与真实数据一致）。</summary>
    private static IReadOnlyList<TrayInfoSection> SampleSections() =>
        new[]
        {
            new TrayInfoSection(
                "token-usage", "minimax", "MiniMax",
                new[]
                {
                    new TrayInfoEntry("5h", 43, "17:14重置"),
                    new TrayInfoEntry("周", 92, "11-30重置", Low: true),
                },
                Accent: "#FF6452",
                AccentTo: "#9A0010"),
            new TrayInfoSection(
                "token-usage", "mimo", "MiMo",
                new[]
                {
                    new TrayInfoEntry("月", 78, "12-18到期"),
                },
                Accent: "#FB8147"),
            new TrayInfoSection(
                "sample", "weather", "天气",
                new[]
                {
                    new TrayInfoEntry("北京", null, "26° 多云"),
                },
                Icon: "🌤"),
        };

    /// <summary>拼装托盘提示文字。</summary>
    private void UpdateTooltip()
    {
        // 有内容 → 系统提示文字只留模式行（空文本 = shell 不弹提示）：
        // 内容改由自绘信息区显示，避免系统提示与浮窗重叠成两份。
        var hasContent = _trayInfo.HasContent;
        var text = hasContent ? string.Empty : _tooltipMode;
        text = TrayUsageFormatter.Truncate(text);

        if (string.Equals(text, _lastTooltip, StringComparison.Ordinal))
        {
            return;
        }

        _lastTooltip = text;
        _notifyIcon.Text = text;
    }

    /// <summary>
    /// 悬停轮询：光标停在托盘图标上 500ms → 显示信息区；离开 → 收起。
    /// （托盘图标的 MouseMove 在溢出区不触发，只能这样轮询。）
    ///
    /// <para><b>本方法必须在 UI 线程上快进快出</b>：它只做「读光标位置 + 读缓存 + 判定」，
    /// 真正去找托盘图标（UIA）的活儿交给后台线程 —— UI 线程等一次 UIA 查询就可能被
    /// 第三方窗口的 provider 拖死 9~20 秒（真机事故，docs/design/27）。</para>
    /// </summary>
    private void OnHoverTick(object? sender, EventArgs e)
    {
        // 预览模式：信息区常驻屏幕中央，不受悬停逻辑影响。
        if (_trayPreview)
        {
            return;
        }

        var visible = _infoWindow is { IsVisible: true };

        // 右键菜单打开期间一律不弹信息区（浮窗会盖住菜单 → 菜单点不动）。
        if (_menu.Visible)
        {
            if (visible)
            {
                CloseInfoWindow();
            }

            _hoverDetector.Reset();
            return;
        }

        if (!_trayInfo.HasContent)
        {
            if (visible)
            {
                CloseInfoWindow();
            }

            _hoverDetector.Reset();
            return;
        }

        if (!NativeMethods.GetCursorPos(out var cursor))
        {
            return;
        }

        // 光标在托盘区域（任务栏 / 溢出区弹层）里才需要找图标 → 后台刷新一次缓存。
        if (TrayIconLocator.IsInTrayArea(cursor))
        {
            RequestIconRectRefresh();
        }

        var hasRect = TryGetCachedIconRect(out var iconRect);
        var overIcon = hasRect && Contains(iconRect, cursor);
        var overPanel = visible && _infoWindow!.ContainsPoint(cursor.X, cursor.Y, 24);

        var action = _hoverDetector.Evaluate(
            overIcon,
            overPanel,
            visible,
            DateTimeOffset.UtcNow,
            HoverDelay);

        switch (action)
        {
            case TrayHoverAction.Show:
                ShowInfoWindow(iconRect);
                break;
            case TrayHoverAction.Hide:
                CloseInfoWindow();
                break;
        }
    }

    /// <summary>
    /// 后台刷新托盘图标矩形（UIA 查询）。
    ///
    /// <para>为什么要后台：UIA 子树的大小由<em>别的程序</em>决定（本机某个浏览器宿主
    /// 一棵子树 9.2 秒）。UI 线程一旦等它，界面就卡死 → 托盘浮窗永远弹不出来、
    /// 系统整体发卡。放在后台线程后，最坏情况只是「图标位置晚几十毫秒拿到」。</para>
    ///
    /// <para>还要防「provider 彻底卡死」：查询线程可能永远不回来。
    /// 超过 <see cref="StuckLookupMs"/> 还没结束就当它死了，本轮放弃并在
    /// <see cref="StuckLookupCooldownMs"/> 内不再发起（免得越堆越多卡死的线程）。</para>
    /// </summary>
    private void RequestIconRectRefresh()
    {
        long generation;
        lock (_iconRectGate)
        {
            if (_iconRectValid && DateTimeOffset.UtcNow - _iconRectAt < IconRectCacheAge)
            {
                return;
            }

            var now = Environment.TickCount64;
            if (now < _iconLookupPausedUntil)
            {
                return;
            }

            if (_iconLookupRunning)
            {
                if (now - _iconLookupStartedAt < StuckLookupMs)
                {
                    return;
                }

                // 查询卡死了：本轮放弃，冷却一段时间内不再发起。
                _iconLookupPausedUntil = now + StuckLookupCooldownMs;
                _log?.Invoke($"查找托盘图标超过 {StuckLookupMs}ms 未返回（已放弃并冷却 {StuckLookupCooldownMs}ms）。");
                return;
            }

            _iconLookupRunning = true;
            _iconLookupStartedAt = now;
            generation = ++_iconLookupGeneration;
        }

        _ = Task.Run(() =>
        {
            var started = Environment.TickCount64;
            var found = TrayIconLocator.TryGetIconRect(out var rect);
            var elapsed = Environment.TickCount64 - started;

            lock (_iconRectGate)
            {
                if (generation == _iconLookupGeneration)
                {
                    _iconLookupRunning = false;
                }

                if (found)
                {
                    _iconRect = rect;
                    _iconRectValid = true;
                    _iconRectAt = DateTimeOffset.UtcNow;
                }
                else
                {
                    // 没找到：图标可能被折叠进溢出区、或者浮层刚关。
                    // 保留旧矩形但标记为「无效」→ 悬停判定会认为图标不在那儿。
                    _iconRectValid = false;
                }
            }

            if (elapsed > 1000)
            {
                _log?.Invoke($"查找托盘图标耗时 {elapsed}ms（UIA 查询偏慢，托盘浮窗会延迟出现）。");
            }
        });
    }

    /// <summary>读缓存里的托盘图标矩形（没有就返回 false）。</summary>
    private bool TryGetCachedIconRect(out NativeMethods.RECT rect)
    {
        lock (_iconRectGate)
        {
            if (_iconRectValid)
            {
                rect = _iconRect;
                return true;
            }
        }

        rect = default;
        return false;
    }

    private static bool Contains(NativeMethods.RECT rect, NativeMethods.POINT point) =>
        point.X >= rect.Left && point.X <= rect.Right
        && point.Y >= rect.Top && point.Y <= rect.Bottom;

    /// <summary>显示信息区（锚在托盘图标上方，底边对齐系统气泡）。</summary>
    private void ShowInfoWindow(NativeMethods.RECT iconRect)
    {
        try
        {
            _infoWindow ??= new TrayInfoWindow();
            _infoWindow.SetContent(_tooltipMode, _trayInfo.Snapshot());
            var (anchor, anchorTop) = TrayIconLocator.GetAnchor(iconRect);
            _infoWindow.ShowNear(iconRect, anchor, anchorTop);
        }
        catch (Exception)
        {
            // 信息区起不来（例如会话受限）→ 静默降级，不影响托盘其它功能。
            CloseInfoWindow();
        }
    }

    /// <summary>收起信息区（并重置悬停计时）。</summary>
    private void CloseInfoWindow()
    {
        _infoWindow?.HideNow();
        _hoverDetector.Reset();
    }

    /// <summary>
    /// 包住所有 <b>WinForms 回调</b>（菜单项 Click、菜单 Opening、托盘图标 MouseClick）。
    ///
    /// <para><b>为什么必须包</b>（2026-12-02 真机事故，docs/design/27）：
    /// WinForms 的消息回调里抛出的异常会走 <c>Application.ThreadContext.OnThreadException</c>，
    /// 它默认弹自己的 <c>ThreadExceptionDialog</c>；而这个对话框的构造函数会去取系统图标
    /// （<c>SystemIcons.GetStockIcon</c>），在本机它抛
    /// 「Win32 handle that was passed to Icon is not valid or is the wrong type」
    /// → 二次异常从 WndProc 里逃出去 → <b>整个进程直接崩掉</b>（0xc000041d）。
    /// 也就是说：一个本可恢复的小异常，会被 WinForms 的错误对话框变成致命崩溃。
    /// 这里先自己兜住（记日志 + 提示），让异常根本没有机会逃到 WinForms 那一层。</para>
    /// </summary>
    private void Guard(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _log?.Invoke($"{what} 失败（已拦截，程序继续运行）。 :: {ex}");
            try
            {
                _notifyIcon?.ShowBalloonTip(2000, "ScreenMate", $"{what}失败：{ex.Message}", ToolTipIcon.Warning);
            }
            catch (Exception)
            {
                // 连提示都弹不出来就算了（不能在这里再抛）。
            }
        }
    }

    /// <summary>
    /// 丢弃信息区窗口（下次悬停自动重建）。
    /// 渲染目标死掉后恢复用（docs/design/26）：旧窗口的每一条窗口消息都会抛异常，
    /// 只能换新窗口（新的 HwndTarget）。
    /// </summary>
    public void DropInfoWindow()
    {
        var window = _infoWindow;
        _infoWindow = null;
        _hoverDetector.Reset();

        if (window is null)
        {
            return;
        }

        try
        {
            window.Close();
        }
        catch (Exception)
        {
            // 旧窗口已经不可救药；重建才是目的。
        }
    }

    /// <summary>同步「模拟副屏」勾选状态（供外部切换时回写）。</summary>
    public void SetSimulationState(bool enabled)
    {
        _simulationItem.Checked = enabled;
    }

    /// <summary>同步「编辑副屏布局」勾选状态（编辑模式开启时打勾）。</summary>
    public void SetLayoutEditModeState(bool enabled)
    {
        _layoutEditItem.Checked = enabled;
        _layoutEditItem.Text = enabled ? "退出布局编辑" : "编辑副屏布局…";
    }

    /// <summary>
    /// 弹一个托盘气泡提示。
    ///
    /// <para><b>为什么必须包异常</b>：WinForms 的 <c>ShowBalloonTip</c> 在提示文字为空时
    /// 直接抛 <c>ArgumentException</c>（「提示文字不能为空」）；而本方法的调用方里
    /// 有托盘菜单回调（WinForms 消息回调）—— 那里抛出的异常会走 WinForms 的
    /// 错误对话框路径，二次异常直接把进程带走（docs/design/27）。
    /// 另外气泡只是「锦上添花」，它失败绝不能连累主流程。</para>
    /// </summary>
    public void Notify(string title, string message)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                // WinForms 不接受空提示文字；退化成标题。
                message = string.IsNullOrWhiteSpace(title) ? "ScreenMate" : title;
            }

            _notifyIcon.BalloonTipTitle = title;
            _notifyIcon.BalloonTipText = message;
            _notifyIcon.ShowBalloonTip(2000);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"托盘气泡提示失败（已忽略）。 :: {ex}");
        }
    }

    private async Task SafeToggleAsync()
    {
        try
        {
            await _onToggle();
        }
        catch (Exception)
        {
            // 托盘回调吞掉异常，避免 unobserved task 打崩进程。
        }
    }

    /// <summary>
    /// 加载托盘图标。图标文件坏了也不能带崩整个程序（托盘图标只是锦上添花）。
    /// </summary>
    private static Icon LoadIcon(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                return new Icon(path);
            }
        }
        catch (Exception)
        {
            // 图标文件损坏 → 退到系统图标。
        }

        try
        {
            return SystemIcons.Application;
        }
        catch (Exception)
        {
            // 系统图标也拿不到 → 造一个空白图标（托盘位置会是个默认图标）。
            // 这里的位图故意不释放：句柄要留给图标用（只在“绝不可能发生”的路径上走到）。
            var bitmap = new Bitmap(16, 16);
            return Icon.FromHandle(bitmap.GetHicon());
        }
    }

    public void Dispose()
    {
        _hoverTimer.Stop();
        _trayInfo.Changed -= OnTrayInfoChanged;
        _infoWindow?.HideNow();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
