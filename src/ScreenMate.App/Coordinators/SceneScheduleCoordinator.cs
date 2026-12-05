using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Settings;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 场景定时切换的接线层（2026-12-04 从组合根抽出来）。
///
/// <para>语义见 docs/design/07-scene-schedule.md：「今天已到点的最新一条启用规则」变化时触发；
/// 手动切换在下个规则时间点前保持有效。</para>
///
/// <para><b>两条纪律</b>：
/// ① 定时器跑在 ThreadPool 上 → 读设置走 <see cref="SettingsMutator"/>（它内部加锁），
///    写触发键走 <see cref="SettingsMutator.Mutate"/>（与 UI 线程的保存共用一把锁，不丢更新）；
/// ② 应用场景会动到热键 / WebView2（<c>HwndSource</c> 必须在有消息泵的线程）→ 交给调用方给的
///    「已切回 UI 线程」的回调去做，本类不碰 WPF。</para>
/// </summary>
public sealed class SceneScheduleCoordinator : IDisposable
{
    private readonly SettingsMutator _settings;
    private readonly Action<string> _applySceneOnUiThread;
    private readonly IAppLog _log;
    private System.Threading.Timer? _timer;

    public SceneScheduleCoordinator(
        SettingsMutator settings,
        Action<string> applySceneOnUiThread,
        IAppLog log)
    {
        _settings = settings;
        _applySceneOnUiThread = applySceneOnUiThread;
        _log = log;
    }

    /// <summary>启动定时检查：启动先补一次（错过的时间点触发），之后 20s 一次轻量比对。</summary>
    public void Start()
    {
        _timer?.Dispose();
        _timer = new System.Threading.Timer(
            _ => SafeCheck(),
            null,
            TimeSpan.FromSeconds(3),
            TimeSpan.FromSeconds(20));
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>
    /// 把调度触发键快照到「截至此刻的最新已到点规则」并落盘。
    /// 任何「用户生效动作」（保存设置 / 手动切场景）之后都要调：定时规则在下个规则时间点前不抢回。
    /// </summary>
    public void SyncTrigger()
    {
        var now = DateTime.Now;
        var rule = SceneScheduler.LatestElapsed(_settings.Live.SceneSchedules, now);
        var key = rule is null ? string.Empty : SceneScheduler.KeyOf(rule, now);
        _settings.Mutate(s => s.LastScheduleTrigger = key);
    }

    private void SafeCheck()
    {
        try
        {
            Check();
        }
        catch (Exception ex)
        {
            _log.Error("场景定时检查失败。", ex);
        }
    }

    private void Check()
    {
        var now = DateTime.Now;
        var rule = SceneScheduler.LatestElapsed(_settings.Live.SceneSchedules, now);
        var key = rule is null ? string.Empty : SceneScheduler.KeyOf(rule, now);
        if (key == _settings.Live.LastScheduleTrigger)
        {
            return;
        }

        // 先落触发键再动手（场景被删也不会无限重试）。
        _settings.Mutate(s => s.LastScheduleTrigger = key);

        if (rule is null
            || string.Equals(rule.SceneId, _settings.Live.ActiveSceneId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // 切回 UI 线程应用场景（调用方给的回调里已经包了 Dispatcher）。
        _log.Info($"定时规则触发：{rule.Time:hh\\:mm} → 场景 {rule.SceneId}。");
        _applySceneOnUiThread(rule.SceneId);
    }
}
