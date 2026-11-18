namespace ScreenMate.Core.Settings;

/// <summary>场景定时规则：到点自动切换到目标场景（语义见 docs/design/07-scene-schedule.md）。</summary>
public sealed class SceneSchedule
{
    /// <summary>规则 id（稳定，重编辑不受影响）。</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>目标场景 id。</summary>
    public string SceneId { get; set; } = string.Empty;

    /// <summary>触发时间点（HH:mm）。</summary>
    public TimeSpan Time { get; set; }

    /// <summary>生效星期；空 = 每天。</summary>
    public List<DayOfWeek> Days { get; set; } = new();

    /// <summary>可临时停用（保留规则）。</summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// 场景调度的纯逻辑：「今天已到点的最新一条启用规则」+ 触发键。
/// 语义：最新已到点规则变化时触发；手动切换（用户意图）在下一个规则时间点前保持有效。
/// </summary>
public static class SceneScheduler
{
    /// <summary>今天（星期匹配）已到点的启用规则里，时间最晚的那条；没有则 null。</summary>
    public static SceneSchedule? LatestElapsed(IEnumerable<SceneSchedule> schedules, DateTime now)
    {
        SceneSchedule? best = null;

        foreach (var schedule in schedules)
        {
            if (!schedule.Enabled)
            {
                continue;
            }

            if (schedule.Days.Count > 0 && !schedule.Days.Contains(now.DayOfWeek))
            {
                continue;
            }

            if (schedule.Time > now.TimeOfDay)
            {
                continue;
            }

            if (best is null || schedule.Time > best.Time)
            {
                best = schedule;
            }
        }

        return best;
    }

    /// <summary>触发键：日期 + 规则 + 时间点（时间点入键，规则被改时间后可重新触发）。</summary>
    public static string KeyOf(SceneSchedule schedule, DateTime now)
        => $"{now:yyyy-MM-dd}|{schedule.Id}|{schedule.Time:hh\\:mm}";
}
