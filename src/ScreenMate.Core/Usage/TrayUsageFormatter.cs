using System.Globalization;
using ScreenMate.Core.Tray;

namespace ScreenMate.Core.Usage;

/// <summary>
/// 用量的排版文案（纯逻辑）：百分比格式、重置文案、日志摘要、托盘提示截断。
///
/// <para><b>为什么不再有「行模型」</b>：v1.7.1 的 <c>UsageRow</c> 是「用量专用的一行」，
/// 托盘升格为宿主的信息区后，行模型换成通用的 <see cref="TrayInfoEntry"/>，
/// 「用量 → 分区」的映射搬到 <see cref="UsageSectionMapper"/>。</para>
///
/// <para>百分比与重置文案的规则与插件 JS 一致（<c>Math.round</c> / 24 小时内显示时刻）。</para>
/// </summary>
public static class TrayUsageFormatter
{
    /// <summary>NotifyIcon.Text 的硬上限（.NET 6+ 超长抛异常，见微软 breaking change 文档）。</summary>
    public const int MaxTooltipChars = 127;

    /// <summary>百分比列的文本："43%" / "100%" / "—"（解析不出来时）。超过 100% 按 100% 显示。</summary>
    public static string FormatPercent(double? usedPercent) => TrayInfoText.FormatPercent(usedPercent);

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
    public static string FormatSummary(IReadOnlyList<TrayInfoSection> sections) =>
        string.Join(
            " | ",
            sections.SelectMany(section => section.Entries.Select(entry => string.Join(
                " ",
                section.Title,
                entry.Label,
                FormatPercent(entry.Percent),
                entry.Text ?? string.Empty).Trim())));

    /// <summary>托盘提示文字的兜底截断（NotifyIcon.Text 上限 127）。</summary>
    public static string Truncate(string text) =>
        text.Length <= MaxTooltipChars ? text : text[..(MaxTooltipChars - 1)] + "…";
}
