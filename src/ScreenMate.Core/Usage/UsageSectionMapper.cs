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
                var reset = TrayUsageFormatter.FormatResetText(window, now);
                var detail = string.IsNullOrWhiteSpace(window.Detail)
                    ? null
                    : reset is null
                        ? window.Detail!.Trim()
                        : window.Detail!.Trim() + " " + reset;

                entries.Add(new TrayInfoEntry(
                    string.IsNullOrWhiteSpace(window.Label) ? "—" : window.Label,
                    window.UsedPercent,
                    detail ?? reset,
                    IsLow(window),
                    ElapsedPercent(window, now)));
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
    /// 周期时间进度 0..100（2026-12-24：托盘条形里用它插一个 <c>|</c> 标出时间进展）。
    ///
    /// <para><b>与插件 JS 的 <c>computeElapsed</c> 同口径</b>：知道重置时刻 + 周期时长才算，
    /// 起点 = 重置时刻 − 时长；不知道时长（到期 / 余额）返回 null → 不硬编造时间进度。
    /// 钳到 0..100（越过重置点 / 时钟偏差不外溢）。</para>
    /// </summary>
    public static double? ElapsedPercent(UsageWindow window, DateTimeOffset now)
    {
        if (window.ResetsAt is not { } resetsAt || window.Duration is not { } duration || duration <= TimeSpan.Zero)
        {
            return null;
        }

        var start = resetsAt - duration;
        return Math.Clamp((now - start) / duration * 100, 0, 100);
    }
}

/// <summary>托盘信息区里 token-usage 的来源 id（宿主内置来源；插件侧用自己的 pluginId）。</summary>
public static class UsageTraySource
{
    /// <summary>来源 id。</summary>
    public const string Id = "token-usage";
}
