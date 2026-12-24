namespace ScreenMate.Core.Usage;

/// <summary>一个额度窗口（MiniMax 的 5h / 周，MiMo 的 月）。</summary>
/// <param name="Label">窗口名（5h / 周 / 月）。</param>
/// <param name="UsedPercent">已用百分比（0..100），解析不出来时为 null。</param>
/// <param name="RemainingPercent">剩余百分比（0..100），解析不出来时为 null。</param>
/// <param name="ResetsAt">下个周期的重置/到期时间（MiniMax 窗口重置点；MiMo 周期结束点），缺失为 null。</param>
/// <param name="IsExpiry">true = 这是「到期」（MiMo / StepFun 周期结束），false = 「重置」（窗口滚动重置）。</param>
/// <param name="Detail">附加文案（如余额「¥110.00」、剩余 Credits）；UsedPercent 为 null 时托盘显示为纯文本行。</param>
/// <param name="Duration">周期总时长（5h 窗口 = 5 小时、周窗口 = 7 天）；null = 不知道
/// （到期类 / 余额类）→ 托盘不画时间进度标记（2026-12-24）。
/// 与插件 JS 的 <c>durationMs</c> 同口径（孪生实现，改一边必同步另一边）。</param>
public sealed record UsageWindow(
    string Label,
    double? UsedPercent,
    double? RemainingPercent,
    DateTimeOffset? ResetsAt = null,
    bool IsExpiry = false,
    string? Detail = null,
    TimeSpan? Duration = null);

/// <summary>一家 provider 的用量快照。</summary>
/// <param name="Id">provider 标识（minimax / mimo / glm / kimicode / stepfun / deepseek / kimi）。</param>
/// <param name="Name">显示名。</param>
/// <param name="Windows">额度窗口列表（至少一个）。</param>
/// <param name="RemainingCredits">MiMo 的剩余 Credits（大整数），MiniMax 为 null。</param>
/// <remarks>
/// 厂商主题色**不在这里**：品牌色只有一份来源 = 插件 manifest 的 <c>theme.providers</c>
/// （副屏 JS 与宿主都读它）。见 docs/archive/25 根因①。
/// </remarks>
public sealed record UsageProvider(
    string Id,
    string Name,
    IReadOnlyList<UsageWindow> Windows,
    double? RemainingCredits = null);

/// <summary>解析结果：要么有 <see cref="Provider"/>，要么有 <see cref="Error"/>。</summary>
public sealed record TokenUsageParseResult(UsageProvider? Provider, string? Error)
{
    public bool Ok => Provider is not null;

    public static TokenUsageParseResult Success(UsageProvider provider) => new(provider, null);

    public static TokenUsageParseResult Fail(string error) => new(null, error);
}
