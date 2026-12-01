namespace ScreenMate.Core.Usage;

/// <summary>
/// 托盘用量浮窗的一行 = 一个额度窗口（MiniMax 的 5h / 周、MiMo 的 月）。
///
/// <para>为什么是「结构化行」而不是一段文字：浮窗是宿主自绘的 WPF 窗口（系统 tooltip 是 shell 画的
/// 比例字体纯文本，列宽不可控 → 永远对不齐，见 docs/design/24）。自绘窗口用 Grid 分列，
/// 列宽按内容像素计算 → 行模型只负责「每格显示什么」，排版交给 Grid。</para>
/// </summary>
/// <param name="ProviderId">provider 标识（minimax / mimo）。</param>
/// <param name="ProviderName">厂商显示名（MiniMax / MiMo）。</param>
/// <param name="BrandColor">厂商主题色（#RRGGBB）；null = 用默认色。</param>
/// <param name="WindowLabel">窗口名（5h / 周 / 月）；没有时是 "—"。</param>
/// <param name="UsedPercent">已用百分比（0..100），解析不出来时为 null。</param>
/// <param name="RemainingPercent">剩余百分比（0..100），解析不出来时为 null。</param>
/// <param name="ResetText">重置/到期文案（"17:14重置" / "12-18到期"）；没有时为 null。</param>
public sealed record UsageRow(
    string ProviderId,
    string ProviderName,
    string? BrandColor,
    string WindowLabel,
    double? UsedPercent,
    double? RemainingPercent,
    string? ResetText)
{
    /// <summary>剩余 ≤ 此值算低额度（浮窗里用颜色强调，不再加 ⚠ 之类的行尾标记）。</summary>
    public const double WarnRemainingPercent = 10;

    /// <summary>是否低额度（剩余 ≤ <see cref="WarnRemainingPercent"/>）。</summary>
    public bool IsLow => RemainingPercent is { } remaining && remaining <= WarnRemainingPercent;
}
