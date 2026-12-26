namespace ScreenMate.Core.Settings;

/// <summary>
/// 旧插件 id 迁移（2026-12-24）：月历插件并入「时间」（clock）后，把旧设置里的
/// <c>calendar</c> 引用迁到 <c>clock</c>（docs/design/46 §六）。
///
/// <para>幂等：没有 <c>calendar</c> 引用时什么都不做（每次启动调用安全）。</para>
/// </summary>
public static class LegacyPluginMigration
{
    public const string LegacyCalendarId = "calendar";
    public const string ClockId = "clock";

    public static void Apply(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        MigrateLayout(settings);
        settings.PluginOrder = RemapIds(settings.PluginOrder);
        settings.DisabledPlugins.RemoveAll(id => string.Equals(id, LegacyCalendarId, StringComparison.OrdinalIgnoreCase));
        foreach (var scene in settings.Scenes)
        {
            scene.PluginIds = RemapIds(scene.PluginIds);
        }
    }

    private static void MigrateLayout(AppSettings settings)
    {
        if (settings.Layout is null || settings.Layout.Count == 0)
        {
            return;
        }

        LayoutItem? clock = null;
        LayoutItem? calendar = null;
        foreach (var item in settings.Layout)
        {
            if (string.Equals(item.PluginId, ClockId, StringComparison.OrdinalIgnoreCase))
            {
                clock = item;
            }
            else if (string.Equals(item.PluginId, LegacyCalendarId, StringComparison.OrdinalIgnoreCase))
            {
                calendar = item;
            }
        }

        if (calendar is null)
        {
            return;
        }

        // 两张都在时保留面积更大的那块位置（旧的默认布局里 calendar 是中间大卡，
        // 合并后的日期海报正好需要它）；旧 clock 位置让出来。
        var winner = clock is null || calendar.W * calendar.H >= clock.W * clock.H ? calendar : clock;
        var merged = new List<LayoutItem>(settings.Layout.Count);
        var inserted = false;
        foreach (var item in settings.Layout)
        {
            var isClock = string.Equals(item.PluginId, ClockId, StringComparison.OrdinalIgnoreCase);
            var isCalendar = string.Equals(item.PluginId, LegacyCalendarId, StringComparison.OrdinalIgnoreCase);
            if (!isClock && !isCalendar)
            {
                merged.Add(item);
                continue;
            }

            if (!inserted)
            {
                merged.Add(new LayoutItem
                {
                    PluginId = ClockId,
                    X = winner.X,
                    Y = winner.Y,
                    W = winner.W,
                    H = winner.H,
                });
                inserted = true;
            }
        }

        settings.Layout = merged;
    }

    private static List<string> RemapIds(List<string>? ids)
    {
        var result = new List<string>();
        if (ids is null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in ids)
        {
            var id = string.Equals(raw, LegacyCalendarId, StringComparison.OrdinalIgnoreCase) ? ClockId : raw;
            if (!string.IsNullOrWhiteSpace(id) && seen.Add(id))
            {
                result.Add(id);
            }
        }

        return result;
    }
}
