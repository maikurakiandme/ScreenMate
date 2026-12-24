using System.Globalization;
using ScreenMate.Core.Tray;

namespace ScreenMate.Core.Usage;

/// <summary>
/// token-usage 的用量快照 → 托盘信息区的分区（通道 A：宿主代取）。
///
/// <para><b>为什么在 Core</b>：这是可测的纯逻辑（AGENTS.md：App 层不写可测逻辑）。
/// 真正的排版在宿主浮窗里做，这里只负责「每格显示什么」。</para>
///
/// <para><b>品牌色从 theme 来</b>（插件 manifest 的 <c>theme.providers</c>）——
/// 颜色只有一份来源，副屏 JS 与宿主读的是同一份（docs/archive/25 根因①）。
/// 没有 theme 时回落到无品牌色（宿主用默认色）。</para>
/// </summary>
public static class UsageSectionMapper
{
    /// <summary>剩余 ≤ 此值算低额度（整行淡红底 + 红色百分比）。</summary>
    public const double WarnRemainingPercent = 10;

    /// <summary>
    /// 用量快照 → 托盘信息区分区（一个 provider 一个分区，额度窗口是分区里的条目）。
    /// </summary>
    /// <param name="providers">有数据的 provider（取数成功的 + 回退的旧数据）。</param>
    /// <param name="now">当前时间（决定重置时间显示「时刻」还是「日期」）。</param>
    /// <param name="themes">品牌主题（provider id → 主题）；null / 缺项 = 不用品牌色。</param>
    /// <param name="errors">provider id → 错误文案（取数失败但有旧数据时）。</param>
    /// <param name="staleNote">整块数据的“旧数据”标记（null = 数据新鲜）。</param>
    public static IReadOnlyList<TrayInfoSection> Build(
        IReadOnlyList<UsageProvider> providers,
        DateTimeOffset now,
        IReadOnlyDictionary<string, TrayProviderTheme>? themes = null,
        IReadOnlyDictionary<string, string>? errors = null,
        string? staleNote = null)
    {
        var sections = new List<TrayInfoSection>();

        foreach (var provider in providers)
        {
            // 注意：?. 会让编译器认为 out 变量“可能未赋值” → 先给初值。
            TrayProviderTheme? theme = null;
            themes?.TryGetValue(provider.Id, out theme);
            string? error = null;
            errors?.TryGetValue(provider.Id, out error);

            var entries = new List<TrayInfoEntry>();
            foreach (var window in provider.Windows)
            {
                var elapsed = ElapsedPercent(window, now);
                var detail = string.IsNullOrWhiteSpace(window.Detail) ? null : window.Detail!.Trim();

                // 有时间刻度（条形的 `|`）时：不再写具体重置时刻（2026-12-24 用户要求：
                // 竖线已经表达了时间进度，重置文案多余又吃 127 字符预算），
                // 但补上**当前档的预算百分比**（`档40%`）：12 格字符条量不出 1/5、1/7 的精确位置
                // （20% 落在 round(2.4)=2 格 =16.7%），已用 18% 时视觉上可能看着已经超过 20%，
                // 把精确预算写出来 → 直接对比百分比列就能得到正确结论。
                // 没时间刻度的行（不知道周期时长：到期类 / GLM 月限额）仍保留重置文案，
                // 否则那行就没有任何时间参照了。
                string? text;
                if (elapsed is not null)
                {
                    var budget = "档" + Math.Round(elapsed.Value, MidpointRounding.AwayFromZero)
                        .ToString("0", CultureInfo.InvariantCulture) + "%";
                    text = detail is null ? budget : budget + " " + detail;
                }
                else
                {
                    var reset = TrayUsageFormatter.FormatResetText(window, now);
                    text = detail is null ? reset : reset is null ? detail : detail + " " + reset;
                }

                entries.Add(new TrayInfoEntry(
                    string.IsNullOrWhiteSpace(window.Label) ? "—" : window.Label,
                    window.UsedPercent,
                    text,
                    IsLow(window),
                    elapsed));
            }

            sections.Add(new TrayInfoSection(
                SourceId: UsageTraySource.Id,
                SectionId: provider.Id,
                Title: theme?.Name ?? provider.Name,
                Entries: entries,
                Accent: theme?.Accent,
                AccentTo: theme?.AccentTo,
                Note: staleNote,
                Error: error));
        }

        return sections;
    }

    /// <summary>低额度判定（剩余 ≤ 10%）。</summary>
    public static bool IsLow(UsageWindow window) =>
        window.RemainingPercent is { } remaining && remaining <= WarnRemainingPercent;

    /// <summary>
    /// 周期时间刻度 0..100（2026-12-24：托盘条形里用它插一个 <c>|</c> 标出「当前档」）。
    ///
    /// <para><b>口径</b>：知道重置时刻 + 周期时长才算，起点 = 重置时刻 − 时长；不知道时长（到期 / 余额）
    /// 返回 null → 不硬编造时间进度。钳到 0..100（越过重置点 / 时钟偏差不外溢）。</para>
    ///
    /// <para><b>按自然时间单位向上取整</b>（2026-12-24 用户确认）：「5 小时窗口的第 1 个小时」
    /// 要对得上 1/5，「周窗口的第 1 天」要对得上 1/7——而不是连续分钟比例
    /// （1h ÷ 7d = 0.6%，在条形上四舍五入成 0 → 第一条永远钉在最左，看不出「第一天」）。
    /// 规则：≤ 24h 的窗口按小时分档（已进入第 k 档 → k/N）、> 24h 的窗口按天分档；
    /// **档的边界按真实时间算**：第 k 档末 = min(k × 单位时长, 周期总时长)，
    /// 预算百分比 = 档末 / 总时长 × 100:
    /// 5h / 7d / 30d 这些整档时长就是 k/N；90 分钟、25 小时这类非整档窗口也得到正确边界
    /// （直接 k / round(时长÷单位) 会把 25h 当成 1 档 = 一开始就 100%）。
    /// 不足 1 档的窗口仍用连续比例。</para>
    /// </summary>
    public static double? ElapsedPercent(UsageWindow window, DateTimeOffset now)
    {
        if (window.ResetsAt is not { } resetsAt || window.Duration is not { } duration || duration <= TimeSpan.Zero)
        {
            return null;
        }

        var elapsed = now - (resetsAt - duration);

        // 还没到起点（例如周期的实际开始时间在未来）→ 0。
        // 刚好在起点（elapsed == 0）算「第 1 个小时/天」——周期刚开始也是第 1 小时，
        // 也盖住 MiniMax 未使用时 end_time = now + 5h 的滚动投影（本地时钟略慢于服务器时 elapsed 是 0/负数级）。
        if (elapsed < TimeSpan.Zero)
        {
            return 0;
        }

        if (elapsed >= duration)
        {
            return 100;
        }

        var unit = duration <= TimeSpan.FromHours(24) ? TimeSpan.FromHours(1) : TimeSpan.FromDays(1);

        if (duration < unit)
        {
            return elapsed / duration * 100;
        }

        var totalUnits = Math.Max(1, (int)Math.Ceiling(duration / unit));
        var index = Math.Clamp((int)Math.Ceiling(elapsed / unit), 1, totalUnits);
        var boundary = TimeSpan.FromTicks(Math.Min(unit.Ticks * index, duration.Ticks));

        return boundary / duration * 100;
    }
}

/// <summary>托盘信息区里 token-usage 的来源 id（宿主内置来源；插件侧用自己的 pluginId）。</summary>
public static class UsageTraySource
{
    /// <summary>来源 id。</summary>
    public const string Id = "token-usage";
}
