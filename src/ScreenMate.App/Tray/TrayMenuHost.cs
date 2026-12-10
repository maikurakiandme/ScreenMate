using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Tray;

// 同名冲突：Core 的菜单项模型 vs App 的菜单行控件。
using CoreMenuItem = ScreenMate.Core.Tray.TrayMenuItem;

namespace ScreenMate.App.Tray;

/// <summary>
/// 托盘菜单的宿主接线：状态 → 菜单内容（Core 的 <see cref="TrayMenuBuilder" />）→ 弹出 / 分发。
///
/// <para><b>为什么从 <c>TrayIconController</c> 里抽出来</b>：控制器已经 600 行封顶（架构预算门禁），
/// 而「菜单内容怎么算、点了之后做什么」是另一件事；抽出来之后控制器只管托盘图标本身。</para>
/// </summary>
public sealed class TrayMenuHost
{
    private readonly Func<bool> _isTakeoverActive;
    private readonly Func<IReadOnlyList<Scene>> _scenes;
    private readonly Func<string> _activeSceneId;
    private readonly Func<IReadOnlyList<DisplayInfo>> _displays;
    private readonly Func<string> _selectedDisplayId;
    private readonly Func<bool> _useFluentMenu;
    private readonly Action _toggle;
    private readonly Action _reload;
    private readonly Action? _layoutEdit;
    private readonly Action? _importPlugin;
    private readonly Action _openSettings;
    private readonly Action? _openLogDirectory;
    private readonly Action<string>? _selectScene;
    private readonly Action<string>? _selectDisplay;
    private readonly Action<bool>? _simulationChanged;
    private readonly Action _exit;
    private readonly Action<string>? _log;

    private readonly FluentTrayMenu _fluent;

    /// <summary>「开发模式」（模拟副屏）的当前状态（两种画法共用）。</summary>
    public bool SimulationEnabled { get; set; }

    /// <summary>「编辑副屏布局」的当前状态（菜单项文本随它切换，两种画法共用）。</summary>
    public bool LayoutEditing { get; set; }

    /// <param name="isTakeoverActive">接管态。</param>
    /// <param name="scenes">场景列表。</param>
    /// <param name="activeSceneId">当前场景 id。</param>
    /// <param name="displays">副屏列表。</param>
    /// <param name="selectedDisplayId">当前接管的副屏 id。</param>
    /// <param name="useFluentMenu">是否用 Fluent 菜单（设置项）。</param>
    /// <param name="toggle">切换接管。</param>
    /// <param name="reload">重新加载副屏内容。</param>
    /// <param name="layoutEdit">编辑副屏布局（可为 null = 不提供这一项）。</param>
    /// <param name="importPlugin">导入插件（可为 null）。</param>
    /// <param name="openSettings">打开设置。</param>
    /// <param name="openLogDirectory">打开日志目录（可为 null）。</param>
    /// <param name="selectScene">选场景。</param>
    /// <param name="selectDisplay">选副屏。</param>
    /// <param name="simulationChanged">模拟副屏开关。</param>
    /// <param name="exit">退出。</param>
    /// <param name="log">日志。</param>
    public TrayMenuHost(
        Func<bool> isTakeoverActive,
        Func<IReadOnlyList<Scene>> scenes,
        Func<string> activeSceneId,
        Func<IReadOnlyList<DisplayInfo>> displays,
        Func<string> selectedDisplayId,
        Func<bool> useFluentMenu,
        Action toggle,
        Action reload,
        Action? layoutEdit,
        Action? importPlugin,
        Action openSettings,
        Action? openLogDirectory,
        Action<string>? selectScene,
        Action<string>? selectDisplay,
        Action<bool>? simulationChanged,
        Action exit,
        Action<string>? log = null)
    {
        _isTakeoverActive = isTakeoverActive;
        _scenes = scenes;
        _activeSceneId = activeSceneId;
        _displays = displays;
        _selectedDisplayId = selectedDisplayId;
        _useFluentMenu = useFluentMenu;
        _toggle = toggle;
        _reload = reload;
        _layoutEdit = layoutEdit;
        _importPlugin = importPlugin;
        _openSettings = openSettings;
        _openLogDirectory = openLogDirectory;
        _selectScene = selectScene;
        _selectDisplay = selectDisplay;
        _simulationChanged = simulationChanged;
        _exit = exit;
        _log = log;
        _fluent = new FluentTrayMenu(log);
    }

    /// <summary>当前菜单内容。</summary>
    /// <returns>菜单项。</returns>
    public IReadOnlyList<CoreMenuItem> BuildItems() => TrayMenuBuilder.Build(new TrayMenuState(
        _isTakeoverActive(),
        _scenes(),
        _activeSceneId(),
        _displays(),
        _selectedDisplayId(),
        SimulationEnabled,
        _layoutEdit is not null,
        _importPlugin is not null,
        _openLogDirectory is not null,
        LayoutEditing));

    /// <summary>弹 Fluent 菜单（设置关掉或失败时返回 false，调用方回退到 WinForms 菜单）。</summary>
    /// <param name="onInvoke">点了某项（按 id）。</param>
    /// <returns>是否成功弹出。</returns>
    public bool TryShowFluent(Action<string> onInvoke)
    {
        if (!_useFluentMenu())
        {
            return false;
        }

        var items = BuildItems();
        if (!_fluent.Show(items, onInvoke))
        {
            return false;
        }

        _log?.Invoke($"托盘菜单：Fluent 菜单已弹出（{items.Count} 项）。");
        return true;
    }

    /// <summary>按 id 分发菜单动作（两种画法共用）。</summary>
    /// <param name="id">菜单项 id。</param>
    public void Invoke(string id)
    {
        switch (id)
        {
            case "takeover":
                _toggle();
                break;
            case "reload":
                _reload();
                break;
            case "layout-edit":
                _layoutEdit?.Invoke();
                break;
            case "import-plugin":
                _importPlugin?.Invoke();
                break;
            case "settings":
                _openSettings();
                break;
            case "open-log":
                _openLogDirectory?.Invoke();
                break;
            case "simulation":
                SimulationEnabled = !SimulationEnabled;
                _simulationChanged?.Invoke(SimulationEnabled);
                break;
            case "exit":
                _exit();
                break;
            default:
                if (id.StartsWith("scene:", StringComparison.Ordinal))
                {
                    _selectScene?.Invoke(id["scene:".Length..]);
                }
                else if (id.StartsWith("display:", StringComparison.Ordinal))
                {
                    _selectDisplay?.Invoke(id["display:".Length..]);
                }

                break;
        }
    }
}
