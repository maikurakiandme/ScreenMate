using System.Drawing;
using System.Windows.Forms;
using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Tray;

using ScreenMate.Core.Themes;

// 同名冲突：Core 的菜单项模型 vs App 的 WPF 菜单行控件 —— 用别名区分。
using CoreMenuItem = ScreenMate.Core.Tray.TrayMenuItem;
using CoreMenuKind = ScreenMate.Core.Tray.TrayMenuItemKind;

namespace ScreenMate.App.Tray;

/// <summary>
/// 托盘图标：左键切换接管/正常，右键菜单。
/// 菜单内容只有一份（Core 的 <see cref="TrayMenuBuilder" />）：Fluent 菜单与 WinForms 回退都只是画法，
/// 文本 / 结构 / 勾选态 / 分发全部走同一个模型（docs/design/40 §七）。
/// 「场景」子菜单在每次打开菜单时重建，永远反映最新场景列表。
///
/// <para><b>托盘信息区</b>（docs/design/29）：内容由插件/宿主往 <see cref="TrayInfoService"/>
/// 里发布，本类把它排成<b>纯文本</b>写进 <c>NotifyIcon.Text</c>（系统托盘 tooltip）。
/// 排版规则全在 Core 的 <see cref="TrayTooltipText"/>（纯逻辑，有单测）。</para>
///
/// <para>三条硬规矩（都是踩过的坑）：
/// <list type="bullet">
/// <item>提示文字总长 ≤ <b>127 字符</b>（.NET 6+ 超长抛异常）→ 由 <see cref="TrayTooltipText"/> 兜底；</item>
/// <item>单行 ≤ <b>47 半角字符</b>（shell 按词折行，红线约 50）→ 超宽行会被拦腰折断；</item>
/// <item>WinForms 的消息回调里抛异常会走它自己的错误对话框 → 二次异常直接把进程带走
/// （0xc000041d，2026-12-02 真机事故）→ 所有回调都走 <see cref="Guard"/>。</item>
/// </list></para>
/// </summary>
public sealed class TrayIconController : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon? _idleIcon;
    private readonly Icon? _activeIcon;

    /// <summary>运行时渲染的图标（跟随主题 / 强调色）；为 null 时回退到静态 .ico。</summary>
    private Icon? _renderedIdle;

    /// <summary>运行时渲染的接管态图标。</summary>
    private Icon? _renderedActive;

    /// <summary>当前是不是接管态（渲染图标与静态图标共用）。</summary>
    private bool _isActive;
    private readonly ContextMenuStrip _menu;

    /// <summary>菜单宿主（内容 + Fluent 弹出 + 按 id 分发）；WinForms 菜单是它的回退画法。</summary>
    private readonly TrayMenuHost _menuHost;

    /// <summary>切换接管（其余动作都经 <see cref="TrayMenuHost.Invoke" /> 按 id 分发，不各留一份）。</summary>
    private readonly Func<Task> _onToggle;

    /// <summary>日志（诊断用；可空）。</summary>
    private readonly Action<string>? _log;

    /// <summary>托盘信息区（宿主所有；插件往这里发布内容）。</summary>
    private readonly TrayInfoService _trayInfo;

    /// <summary>UI 线程调度器（发布方可能在后台线程 → 要切回来）。</summary>
    private readonly System.Windows.Threading.Dispatcher _dispatcher;

    /// <summary>上次写进托盘的完整提示文字（没变化就别反复 Shell_NotifyIcon）。</summary>
    private string _lastTooltip = DefaultTooltipText;

    /// <summary>
    /// 托盘提示的占位文字（没有任何内容时用；否则提示为空 = 悬停什么都不显示）。
    /// <para>原本这里写的是模式行（「ScreenMate — 接管模式已启用」），
    /// 2026-12-04 用户决定删掉：托盘图标本身就分接管 / 空闲两套图 → 模式一眼可辨，
    /// 文字既冗余又吃 127 字符预算。</para>
    /// </summary>
    private const string DefaultTooltipText = "ScreenMate";

    /// <summary>
    /// 预览模式（--tray-preview）：把最终提示文字打到日志（排版目检用，不接管）。
    /// </summary>
    private bool _trayPreview;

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
        Action<string>? log = null,
        Func<bool>? useFluentMenu = null)
    {
        _trayInfo = trayInfo;
        _log = log;

        _menuHost = new TrayMenuHost(
            () => _isActive,
            () => sceneProvider?.Invoke() ?? Array.Empty<Scene>(),
            () => activeSceneId?.Invoke() ?? string.Empty,
            () => displayProvider?.Invoke() ?? Array.Empty<DisplayInfo>(),
            () => selectedDisplayId?.Invoke() ?? string.Empty,
            () => useFluentMenu?.Invoke() != false,
            () => _ = SafeToggleAsync(),
            onReload,
            onLayoutEdit,
            onImportPlugin,
            onSettings,
            onOpenLogDirectory,
            onSceneSelected,
            onDisplaySelected,
            enabled => onSimulationChanged?.Invoke(enabled),
            onExit,
            log);
        _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _onToggle = onToggle;

        // WinForms 回退菜单也是「画法」：每次打开时按 TrayMenuBuilder 的输出重建。
        _menu = new ContextMenuStrip();
        _menu.Opening += (_, _) => Guard("托盘菜单：重建", RebuildMenu);
        RebuildMenu();

        _notifyIcon = new NotifyIcon
        {
            Icon = LoadIcon(iconPath),
            Text = "ScreenMate",
            Visible = true,

            // **不**设 ContextMenuStrip：右键统一由我们分流（Fluent 菜单 / WinForms 回退），
            // 否则两条路会各弹一次。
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
            else if (e.Button == MouseButtons.Right)
            {
                Guard("托盘图标：右键菜单", ShowContextMenu);
            }
        };

        // 插件/宿主发布了新内容 → 重排提示文字。
        _trayInfo.Changed += OnTrayInfoChanged;
    }

    /// <summary>
    /// 诊断入口：在当前光标处弹一次菜单（<c>SCREENMATE_TRAY_MENU_PREVIEW=1</c> 用）。
    /// 托盘图标在溢出区时合成点击打不开弹层，验证菜单形态 / 键盘导航就靠它。
    /// </summary>
    public void ShowMenuForPreview() => Guard("托盘菜单预览", ShowContextMenu);

    /// <summary>右键：优先 Fluent 菜单，失败或被设置关掉就回退到 WinForms 菜单。</summary>
    private void ShowContextMenu()
    {
        if (_menuHost.TryShowFluent(id => Guard($"托盘菜单：{id}", () => _menuHost.Invoke(id))))
        {
            return;
        }

        _log?.Invoke("Fluent 托盘菜单不可用或已关闭，本次用 WinForms 菜单。");
        RebuildMenu();
        _menu.Show(Cursor.Position);
    }

    /// <summary>重建右键菜单（WinForms 回退画法；每次打开时拉最新状态）。</summary>
    private void RebuildMenu()
    {
        _menu.Items.Clear();
        AddWinFormsItems(_menu.Items, _menuHost.BuildItems());
    }

    /// <summary>
    /// 把 <see cref="TrayMenuBuilder" /> 的输出画成 WinForms 菜单。
    /// 勾选态用 WinForms 原生对勾（回退画法不带图标列）；点击一律按 id 走 <see cref="TrayMenuHost.Invoke" />。
    /// </summary>
    private void AddWinFormsItems(ToolStripItemCollection collection, IReadOnlyList<CoreMenuItem> items)
    {
        foreach (var item in items)
        {
            switch (item.Kind)
            {
                case CoreMenuKind.Separator:
                    collection.Add(new ToolStripSeparator());
                    break;
                case CoreMenuKind.Submenu:
                    var submenu = new ToolStripMenuItem(item.Text);
                    if (item.Children is { } children)
                    {
                        AddWinFormsItems(submenu.DropDownItems, children);
                    }

                    collection.Add(submenu);
                    break;
                default:
                    var row = new ToolStripMenuItem(item.Text)
                    {
                        Checked = item.IsChecked,
                        CheckOnClick = false,
                        Enabled = item.IsEnabled,
                    };
                    var label = item.Text;
                    var id = item.Id;
                    row.Click += (_, _) => Guard($"托盘菜单：{label}", () => _menuHost.Invoke(id));
                    collection.Add(row);
                    break;
            }
        }
    }

    /// <summary>更新托盘图标状态（菜单内容在每次打开时由 TrayMenuBuilder 现算，勾选态含在内）。</summary>
    public void SetTakeoverState(bool active)
    {
        _isActive = active;
        UpdateTooltip();

        ApplyIcon();
    }

    /// <summary>
    /// 按当前主题 / 强调色重画托盘图标（两态同形，只靠颜色区分：空闲 = 中性色，接管 = 强调色）。
    /// </summary>
    /// <param name="idle">空闲态图标颜色。</param>
    /// <param name="active">接管态图标颜色。</param>
    public void ApplyThemeIcons(ThemeColor idle, ThemeColor active)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(new Action(() => ApplyThemeIcons(idle, active)));
            return;
        }

        var idleIcon = TrayIconRenderer.Render(idle);
        var activeIcon = TrayIconRenderer.Render(active);
        if (idleIcon is null || activeIcon is null)
        {
            idleIcon?.Dispose();
            activeIcon?.Dispose();
            _log?.Invoke("托盘图标渲染失败，继续用静态图标。");
            return;
        }

        var oldIdle = _renderedIdle;
        var oldActive = _renderedActive;
        _renderedIdle = idleIcon;
        _renderedActive = activeIcon;

        ApplyIcon();

        oldIdle?.Dispose();
        oldActive?.Dispose();
    }

    private void ApplyIcon()
    {
        if (_renderedIdle is not null && _renderedActive is not null)
        {
            _notifyIcon.Icon = _isActive ? _renderedActive : _renderedIdle;
            return;
        }

        if (_activeIcon is not null)
        {
            _notifyIcon.Icon = _isActive ? _activeIcon : _idleIcon;
        }
    }

    /// <summary>信息区内容变了 → 重排提示文字。</summary>
    private void OnTrayInfoChanged()
    {
        // 发布方可能是后台取数线程（TokenUsage 的轮询）→ WinForms 对象只能在 UI 线程碰，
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

        if (_trayPreview)
        {
            LogTrayPreview();
        }
    }

    /// <summary>预览模式：把最终提示文字打到日志（--tray-preview，排版目检用）。</summary>
    public void EnableTrayPreview()
    {
        _trayPreview = true;
        LogTrayPreview();
    }

    /// <summary>把当前提示文字打进日志（多行原样输出，便于目检对齐）。</summary>
    private void LogTrayPreview()
    {
        var text = ComposeTooltip();
        _log?.Invoke($"[托盘提示] {text.Replace("\n", " ⏎ ")}");
        _log?.Invoke($"[托盘提示] 长度 {text.Length}/{TrayTooltipText.MaxChars}，逐行：");
        foreach (var line in text.Split('\n'))
        {
            _log?.Invoke($"  |{line}|  宽 {TrayTooltipText.EstimateWidth(line)}");
        }
    }

    /// <summary>
    /// 拼装提示文字：只有信息区内容（没有模式行，见 <see cref="DefaultTooltipText"/>）。
    /// 排版规则见 Core 的 <see cref="TrayTooltipText"/>。
    /// </summary>
    private string ComposeTooltip()
    {
        var text = TrayTooltipText.Compose(_trayInfo.Snapshot());

        // 一条内容都没有时写占位文字：提示为空 = 悬停什么都不显示。
        return text.Length > 0 ? text : DefaultTooltipText;
    }

    /// <summary>把排好的文字写进托盘提示（没变化就不重复写，省 Shell_NotifyIcon 调用）。</summary>
    private void UpdateTooltip()
    {
        var text = ComposeTooltip();

        if (string.Equals(text, _lastTooltip, StringComparison.Ordinal))
        {
            return;
        }

        _lastTooltip = text;

        // NotifyIcon.Text 上限 127 字符，超了 .NET 6+ 直接抛异常 → 兜底（正常路径不会触发）。
        try
        {
            _notifyIcon.Text = text.Length <= TrayTooltipText.MaxChars
                ? text
                : text[..(TrayTooltipText.MaxChars - 1)] + TrayTooltipText.OverflowMarker;
        }
        catch (Exception ex)
        {
            _log?.Invoke($"写托盘提示失败（已忽略）。 :: {ex}");
        }
    }

    /// <summary>同步「开发模式」（模拟副屏）状态（供外部切换时回写；菜单打开时重建会带上它）。</summary>
    public void SetSimulationState(bool enabled)
    {
        _menuHost.SimulationEnabled = enabled;
    }

    /// <summary>同步「编辑副屏布局」状态（菜单项文本随它切换：编辑中 = 「退出布局编辑」）。</summary>
    public void SetLayoutEditModeState(bool enabled)
    {
        _menuHost.LayoutEditing = enabled;
    }

    /// <summary>
    /// 包住所有 <b>WinForms 回调</b>（菜单项 Click、菜单 Opening、托盘图标 MouseClick）。
    ///
    /// <para><b>为什么必须包</b>（2026-12-02 真机事故，docs/archive/27）：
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
    /// 弹一个托盘气泡提示。
    ///
    /// <para><b>为什么必须包异常</b>：WinForms 的 <c>ShowBalloonTip</c> 在提示文字为空时
    /// 直接抛 <c>ArgumentException</c>（「提示文字不能为空」）；而本方法的调用方里
    /// 有托盘菜单回调（WinForms 消息回调）—— 那里抛出的异常会走 WinForms 的
    /// 错误对话框路径，二次异常直接把进程带走（docs/archive/27）。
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
            // 系统图标也拿不到 → 渲染一个中性色字形图标。
            // **不要用 Icon.FromHandle(bitmap.GetHicon())**：那条路会留下没人销毁的图标句柄
            // （docs/design/28 的 GDI 泄漏就是这类写法攒出来的）。
            return TrayIconRenderer.Render(ThemeRamps.Grey(84)) ?? SystemIcons.WinLogo;
        }
    }

    public void Dispose()
    {
        _trayInfo.Changed -= OnTrayInfoChanged;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _renderedIdle?.Dispose();
        _renderedActive?.Dispose();
        _idleIcon?.Dispose();
        _activeIcon?.Dispose();
    }
}
