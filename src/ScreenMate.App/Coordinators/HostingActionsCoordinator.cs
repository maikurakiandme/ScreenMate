using System.Windows;
using ScreenMate.App.Interop;
using ScreenMate.App.Settings;
using ScreenMate.Content.Hosting;
using ScreenMate.Core.Settings;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 托管模式的动作编排（2026-12-12 从组合根抽出；架构预算门禁）：
/// 托盘「托管模式」开关、托盘「托管应用」选应用、设置保存后的状态同步。
///
/// <para>互斥语义（与接管）在这里执行：开托管先退接管（<see cref="ToggleHostingAsync" />）；
/// 开接管先退托管的把守在组合根的 <c>StateChanged</c> 单点（所有进接管的路径都过那里）。</para>
///
/// <para>维持（定时巡查挪窗）在 <see cref="HostedAppsCoordinator" />；这里只做「动作」。</para>
/// </summary>
public sealed class HostingActionsCoordinator
{
    private readonly Func<AppSettings> _settings;
    private readonly SettingsMutator? _mutator;
    private readonly HostedAppsCoordinator? _hosting;
    private readonly Func<bool> _takeoverActive;
    private readonly Func<Task> _exitTakeover;
    private readonly Action<string> _notify;
    private readonly Action<string>? _log;
    private readonly Func<Window?> _ownerProvider;

    /// <summary>上次同步时的托管列表（差量：移出列表的应用要立即回主屏）。</summary>
    private List<string> _lastNames = new();

    /// <param name="settings">生效设置。</param>
    /// <param name="mutator">生效设置唯一写入口。</param>
    /// <param name="hosting">托管维持协调器。</param>
    /// <param name="takeoverActive">接管当前是否活动。</param>
    /// <param name="exitTakeover">退出接管（开托管前先退，互斥）。</param>
    /// <param name="notify">托盘提示。</param>
    /// <param name="log">日志。</param>
    /// <param name="ownerProvider">选择器对话框的 owner。</param>
    public HostingActionsCoordinator(
        Func<AppSettings> settings,
        SettingsMutator? mutator,
        HostedAppsCoordinator? hosting,
        Func<bool> takeoverActive,
        Func<Task> exitTakeover,
        Action<string> notify,
        Action<string>? log = null,
        Func<Window?>? ownerProvider = null)
    {
        _settings = settings;
        _mutator = mutator;
        _hosting = hosting;
        _takeoverActive = takeoverActive;
        _exitTakeover = exitTakeover;
        _notify = notify;
        _log = log;
        _ownerProvider = ownerProvider ?? (() => null);
    }

    /// <summary>
    /// 托管模式开关（托盘「托管模式」）：与接管模式互斥 ——
    /// 开托管 = 自动退出接管（副屏只显示托管应用）；开接管 = 自动退出托管。
    /// </summary>
    public async Task ToggleHostingAsync()
    {
        var hosting = _settings().HostedApp;
        if (hosting.Enabled)
        {
            _mutator?.Mutate(s => s.HostedApp.Enabled = false);
            _hosting?.Stop();
            _notify("托管关了，应用都回主屏了。");
            return;
        }

        if (hosting.ProcessNames.Count == 0)
        {
            _notify("还没选托管应用，先点「托管应用」选一个。");
            return;
        }

        // 互斥：开托管前先退接管。
        if (_takeoverActive())
        {
            await _exitTakeover();
        }

        _mutator?.Mutate(s => s.HostedApp.Enabled = true);
        _hosting?.Start();
        _notify("托管中，应用都在副屏。");
    }

    /// <summary>
    /// 「托管应用」入口（托盘）：打开选择器挑应用（可反复点、多选）。
    /// 选择即入列；托管模式开着时新应用立即生效。
    /// </summary>
    public void PickHostedApps()
    {
        try
        {
            var candidates = HostedAppPlanner.PickableApps(
                new Win32HostedWindowService().Enumerate(),
                Path.GetFileNameWithoutExtension(Environment.ProcessPath),
                _settings().HostedApp.ProcessNames);
            var picker = new HostedAppPickerWindow(candidates)
            {
                Owner = _ownerProvider(),
            };

            if (picker.ShowDialog() != true || picker.SelectedProcessNames.Count == 0)
            {
                return;
            }

            var added = new List<string>();
            _mutator?.Mutate(s =>
            {
                foreach (var name in picker.SelectedProcessNames)
                {
                    var normalized = HostedAppSettings.NormalizeProcessName(name);
                    if (normalized.Length > 0 && !s.HostedApp.ProcessNames.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                    {
                        s.HostedApp.ProcessNames.Add(normalized);
                        added.Add(normalized);
                    }
                }
            });

            if (added.Count == 0)
            {
                _notify("这些应用都已经在托管列表里了。");
                return;
            }

            _notify(_settings().HostedApp.Enabled
                ? $"已加入托管：{string.Join("、", added)}。"
                : $"已加入托管列表：{string.Join("、", added)}。开「托管模式」后生效。");
        }
        catch (Exception ex)
        {
            _log?.Invoke($"选择托管应用失败：{ex.Message}");
            _notify($"选托管应用失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 按生效设置同步托管模式（设置保存 / 启动时调）。
    /// 含差量：从列表移除的应用立即回主屏（「取消应用托管后，它就正常回到第一屏」），
    /// 新加入的应用由巡查（1s）收进副屏。
    /// </summary>
    public void SyncFromSettings()
    {
        var current = _settings().HostedApp.ProcessNames
            .Select(HostedAppSettings.NormalizeProcessName)
            .Where(n => n.Length > 0)
            .ToList();

        foreach (var removed in _lastNames.Where(n => !current.Contains(n, StringComparer.OrdinalIgnoreCase)))
        {
            _hosting?.ReturnAppToPrimary(removed);
        }

        _lastNames = current;

        if (_hosting is null)
        {
            return;
        }

        if (_settings().HostedApp.Enabled)
        {
            _hosting.Start();
        }
        else
        {
            _hosting.Stop();
        }
    }
}
