using System.Globalization;

namespace ScreenMate.Core.Usage;

/// <summary>
/// 托盘用量浮窗的内容排版（纯逻辑）：用量快照 → 结构化行（<see cref="UsageRow"/>）。
///
/// <para>为什么在 Core：浮窗是 App 层 UI，但「每格显示什么」是可测逻辑（AGENTS.md「App 层不写可测逻辑」）。
/// 真正的排版（列宽、对齐）在浮窗的 Grid 里做 —— App 层只负责把行变成控件。</para>
///
/// <para>为什么不是一段文字（v1.5.0 的做法）：系统托盘 tooltip 是 **shell 画的纯文本**
/// （szTip），字体固定为系统 UI 字体（比例字体）、列宽不可控 →
/// 「实心/空心块宽度不一致」「百分比位数不同」「厂商名长度不同」三类对不齐都是这个限制的必然结果。
/// 实测（Segoe UI 9pt，GDI+ 前进宽度）：■ 10.34px、□ 7.25px（差 28%）、
/// 字母 M 10.78 / A 7.74 / i 2.91px（空格补不齐）→ 纯文本里做不到「分段严格对齐」。
/// 改成宿主自绘浮窗后，列宽由 Grid 按像素算 → 严格对齐。详见 docs/design/24。</para>
///
/// <para>本类的职责边界：</para>
/// <list type="bullet">
/// <item>一行 = 一个额度窗口（厂商名、窗口名各占一列，不再拼成一段文字）；</item>
/// <item>百分比格式化成 "43%" / "—"（四舍五入到整数，规则与插件 JS 的 Math.round 对齐）；</item>
/// <item>重置尾巴格式化成 "17:14重置" / "11-30重置" / "12-18到期"（24 小时内显示时刻，更远显示日期）；</item>
/// <item>低额度判定（剩余 ≤ 10%）交给 <see cref="UsageRow.IsLow"/>，浮窗据此改颜色。</item>
/// </list>
/// </summary>
public static class TrayUsageFormatter
{
    /// <summary>NotifyIcon.Text 的硬上限（.NET 6+ 超长抛异常，见微软 breaking change 文档）。</summary>
    public const int MaxTooltipChars = 127;

    /// <summary>
    /// 用量快照 → 浮窗的行（每个额度窗口一行；厂商名、窗口名、百分比、重置文案各占一列）。
    /// </summary>
    /// <param name="providers">有数据的 provider（取数成功的 + 回退的旧数据）。</param>
    /// <param name="now">当前时间（决定重置时间显示「时刻」还是「日期」）。</param>
    public static IReadOnlyList<UsageRow> BuildRows(
        IReadOnlyList<UsageProvider> providers,
        DateTimeOffset now)
    {
        var rows = new List<UsageRow>();

        foreach (var provider in providers)
        {
            foreach (var window in provider.Windows)
            {
                rows.Add(new UsageRow(
                    provider.Id,
                    provider.Name,
                    provider.BrandColor,
                    string.IsNullOrWhiteSpace(window.Label) ? "—" : window.Label,
                    window.UsedPercent,
                    window.RemainingPercent,
                    FormatResetText(window, now)));
            }
        }

        return rows;
    }

    /// <summary>百分比列的文本："43%" / "100%" / "—"（解析不出来时）。超过 100% 按 100% 显示。</summary>
    public static string FormatPercent(double? usedPercent) =>
        usedPercent is null
            ? "—"
            : Math.Round(Math.Clamp(usedPercent.Value, 0, 100), MidpointRounding.AwayFromZero)
                .ToString("0", CultureInfo.InvariantCulture) + "%";

    /// <summary>
    /// 重置尾巴："17:14重置"（24 小时内，显示时刻）/ "11-30重置"（更远，显示日期）/ "12-18到期"（MiMo 周期结束）。
    /// 没有重置时间时返回 null。
    /// </summary>
    public static string? FormatResetText(UsageWindow window, DateTimeOffset now)
    {
        if (window.ResetsAt is not { } resetsAt)
        {
            return null;
        }

        if (window.IsExpiry)
        {
            return resetsAt.ToString("MM-dd", CultureInfo.InvariantCulture) + "到期";
        }

        var near = resetsAt - now < TimeSpan.FromHours(24);
        return near
            ? resetsAt.ToString("HH:mm", CultureInfo.InvariantCulture) + "重置"
            : resetsAt.ToString("MM-dd", CultureInfo.InvariantCulture) + "重置";
    }

    /// <summary>「旧数据 12:34」（取数失败回退旧数据时的标记，浮窗标题行右侧）。</summary>
    public static string FormatStaleNote(DateTimeOffset updatedAt) =>
        "旧数据 " + updatedAt.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>日志用的一行摘要（不用图形字符，够定位问题就行）。</summary>
    public static string FormatSummary(IReadOnlyList<UsageRow> rows) =>
        string.Join(
            " | ",
            rows.Select(r => string.Join(
                " ",
                r.ProviderName,
                r.WindowLabel,
                FormatPercent(r.UsedPercent),
                r.ResetText ?? string.Empty).Trim()));

    /// <summary>托盘提示文字的兜底截断（NotifyIcon.Text 上限 127）。</summary>
    public static string Truncate(string text) =>
        text.Length <= MaxTooltipChars ? text : text[..(MaxTooltipChars - 1)] + "…";
}
