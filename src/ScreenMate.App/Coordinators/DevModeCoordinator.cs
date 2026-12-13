using System;
using System.Linq;
using System.Threading.Tasks;
using ScreenMate.App.Windows;
using ScreenMate.Core.Display;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 开发模式（2026-12-13 从组合根抽出）：模拟副屏（<c>--dev-sim</c>）与
/// 仪表盘预览（<c>--dev-preview</c>）。只在调试路径上使用，正常运行不参与。
/// 方案与验证清单见 docs/research/03-headless-debugging.md。
/// </summary>
public sealed class DevModeCoordinator
{
    private readonly Func<SimulatedDisplayTopology?> _topology;
    private readonly Func<ScreenContainerWindow?> _container;
    private readonly Func<SecondaryScreenProvider?> _secondaryProvider;
    private readonly Func<int> _dashboardColumns;
    private readonly Func<string?> _wallpaperRootFolder;
    private readonly Action<bool> _setDevPreviewShown;
    private readonly Action<string> _logInfo;
    private readonly Action<string, Exception> _logError;
    private readonly Action<string> _showEnvironmentError;

    /// <param name="topology">显示器拓扑（含模拟屏开关）。</param>
    /// <param name="container">副屏容器（预览形态切换 / 上屏）。</param>
    /// <param name="secondaryProvider">副屏选择器（「当前选中的那块」模拟屏）。</param>
    /// <param name="dashboardColumns">仪表盘列数（上屏用）。</param>
    /// <param name="wallpaperRootFolder">壁纸根目录（上屏用）。</param>
    /// <param name="setDevPreviewShown">预览窗已显示的标记（拓扑清理要补偿它）。</param>
    /// <param name="logInfo">日志。</param>
    /// <param name="logError">错误日志。</param>
    /// <param name="showEnvironmentError">环境类错误的人话提示（只弹一次）。</param>
    public DevModeCoordinator(
        Func<SimulatedDisplayTopology?> topology,
        Func<ScreenContainerWindow?> container,
        Func<SecondaryScreenProvider?> secondaryProvider,
        Func<int> dashboardColumns,
        Func<string?> wallpaperRootFolder,
        Action<bool> setDevPreviewShown,
        Action<string> logInfo,
        Action<string, Exception> logError,
        Action<string> showEnvironmentError)
    {
        _topology = topology ?? throw new ArgumentNullException(nameof(topology));
        _container = container ?? throw new ArgumentNullException(nameof(container));
        _secondaryProvider = secondaryProvider ?? throw new ArgumentNullException(nameof(secondaryProvider));
        _dashboardColumns = dashboardColumns ?? throw new ArgumentNullException(nameof(dashboardColumns));
        _wallpaperRootFolder = wallpaperRootFolder ?? throw new ArgumentNullException(nameof(wallpaperRootFolder));
        _setDevPreviewShown = setDevPreviewShown ?? throw new ArgumentNullException(nameof(setDevPreviewShown));
        _logInfo = logInfo ?? throw new ArgumentNullException(nameof(logInfo));
        _logError = logError ?? throw new ArgumentNullException(nameof(logError));
        _showEnvironmentError = showEnvironmentError ?? throw new ArgumentNullException(nameof(showEnvironmentError));
    }

    /// <summary>开发：开关「模拟副屏」（无外接屏时调试接管链路）。</summary>
    public void ApplySimulation(bool enabled, int screenCount = 1, string side = SimulatedDisplayTopology.DefaultSide)
    {
        var topology = _topology();
        if (topology is null)
        {
            return;
        }

        // 开启：先插上模拟屏，再把容器切到预览形态并落在「当前选中的那块」模拟屏上。
        // 关闭：先把容器切回全屏形态，再拔模拟屏（否则容器会停留在预览状态）。
        if (enabled)
        {
            topology.SetSimulation(true, screenCount, side);
            _container()?.SetPreviewMode(true, SelectedSecondaryRect());
        }
        else
        {
            _container()?.SetPreviewMode(false, topology.SimulatedSecondary);
            topology.SetSimulation(false, screenCount, side);
        }

        _logInfo(enabled
            ? $"开发模拟副屏已开启（{screenCount} 块）：{topology.SimulatedSecondary}（容器切窗口化预览）。"
            : "开发模拟副屏已关闭。");
    }

    /// <summary>当前选中的副屏矩形（优先用选择器；没有则回退到第一块副屏）。</summary>
    public ScreenRect SelectedSecondaryRect()
    {
        var topology = _topology();
        if (topology is null)
        {
            return default;
        }

        var selected = _secondaryProvider()?.Current;
        if (selected is not null)
        {
            return selected.Rect;
        }

        var first = topology.SecondaryScreens.FirstOrDefault();
        return first?.Rect ?? default;
    }

    /// <summary>开发：直接显示仪表盘预览窗口（不进入接管模式）。</summary>
    public async Task ShowDevPreviewAsync()
    {
        var container = _container();
        var topology = _topology();
        if (container is null || topology is null)
        {
            return;
        }

        try
        {
            container.SetPreviewMode(true, topology.SimulatedSecondary);
            await container.ShowOnScreenAsync(
                topology.SimulatedSecondary,
                _dashboardColumns(),
                _wallpaperRootFolder());
            _setDevPreviewShown(true);
            _logInfo("开发预览窗口已显示（未进入接管模式）。");
        }
        catch (Exception ex)
        {
            _logError("开发预览窗口显示失败。", ex);
            _showEnvironmentError(ex.Message);
        }
    }
}
