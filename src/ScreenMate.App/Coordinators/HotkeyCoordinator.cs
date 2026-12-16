using ScreenMate.App.Hosting;
using ScreenMate.App.Interop;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 紧急恢复热键的接线层（2026-12-13 从组合根抽出来）。
///
/// <para>三件事：注册 / 重注册系统热键（<see cref="HotkeyService" />）；
/// 按键轮询兜底（<see cref="HotkeyWatcher" />，系统热键可能被别的程序抢走）；
/// 触发后的去抖与恢复（<c>EmergencyResetAsync</c>）。</para>
///
/// <para><b>为什么单独一类</b>：热键这块散在组合根三处（注册方法 / 退出清理 / 设置保存后的重注册），
/// 且「双路径触发 + 去抖」是有状态的逻辑，埋在组合根里没有回归网。</para>
/// </summary>
public sealed class HotkeyCoordinator : IDisposable
{
    private readonly Func<TakeoverController?> _controller;
    private readonly Action<string, string> _notify;
    private readonly Action<string, string> _notifyProblem;
    private readonly IAppLog _log;

    private HotkeyService? _hotkey;
    private HotkeyWatcher? _emergencyWatcher;
    private DateTime _lastEmergencyReset = DateTime.MinValue;

    /// <param name="controller">接管控制器（热键只在接管中有意义）。</param>
    /// <param name="notify">托盘提示（title, message；顺利类状态播报，静默启动会话里不弹）。</param>
    /// <param name="notifyProblem">问题类提示（title, message；任何模式都弹）。</param>
    /// <param name="log">日志。</param>
    public HotkeyCoordinator(
        Func<TakeoverController?> controller,
        Action<string, string> notify,
        Action<string, string> notifyProblem,
        IAppLog log)
    {
        _controller = controller;
        _notify = notify;
        _notifyProblem = notifyProblem;
        _log = log;
    }

    /// <summary>注册（或换键重注册）紧急恢复热键。旧的热键与轮询先释放。</summary>
    public void Register(string gesture)
    {
        _hotkey?.Dispose();
        _hotkey = null;
        _emergencyWatcher?.Dispose();
        _emergencyWatcher = null;

        var parsed = HotkeyGesture.Parse(gesture);
        if (parsed is null)
        {
            _log.Error($"无法解析紧急恢复热键：{gesture}");
            return;
        }

        try
        {
            _hotkey = new HotkeyService(parsed, () => _ = EmergencyResetAsync(), message => _log.Info(message));
            _log.Info($"紧急恢复热键已注册：{gesture}");
        }
        catch (Exception ex)
        {
            _log.Error($"注册紧急恢复热键失败（{gesture}）。", ex);
            // 安全相关，必须让用户看见：还有按键轮询兜底，但要提示去换组合键。
            _notifyProblem(
                "ScreenMate",
                $"紧急恢复热键 {gesture} 被别的程序占用了；已改用按键轮询兜底，可在设置里换个组合键。");
        }

        // 兜底：系统热键可能被其他程序抢走或收不到合成输入，轮询按键状态双保险。
        _emergencyWatcher = new HotkeyWatcher(parsed, KeyboardState.IsDown, TimeSpan.FromMilliseconds(20));
        _emergencyWatcher.Triggered += () =>
        {
            _log.Info("检测到紧急恢复组合键按下。");
            if (_controller() is { IsActive: true })
            {
                _ = EmergencyResetAsync();
            }
            else
            {
                _log.Info("当前不在接管状态，忽略。");
            }
        };
    }

    private async Task EmergencyResetAsync()
    {
        var controller = _controller();
        if (controller is null)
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
        await controller.EmergencyResetAsync();
        _notify("ScreenMate", "恢复正常模式，鼠标还你了。");
    }

    public void Dispose()
    {
        _emergencyWatcher?.Dispose();
        _hotkey?.Dispose();
    }
}
