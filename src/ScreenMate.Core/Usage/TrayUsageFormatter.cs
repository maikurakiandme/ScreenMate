using System.Globalization;

namespace ScreenMate.Core.Usage;

/// <summary>
/// 托盘提示的用量排版（纯逻辑）：用量快照 → 多行文字块，再与模式行拼成最终提示文字。
///
/// <para>为什么在 Core：托盘是 App 层 UI，但「怎么排」是可测逻辑（AGENTS.md「App 层不写可测逻辑」）。</para>
///
/// <para>格式（每个额度窗口一行，实测渲染见 docs/design/12「托盘用量提示」）：</para>
/// <code>
/// ScreenMate — 正常模式
/// ■■■■■■■■  100% MiniMax 5h 12:34重置 ⚠
/// ■■■■■■□□   70% MiniMax 周 12-01重置
/// ■■□□□□□□   19% MiMo 月 剩 8.9B 12-31到期
/// </code>
///
/// <para>每行回答两个问题：<b>当前用量</b>（条形 + 百分比）与<b>下个周期什么时候重置</b>（行尾时间）。
/// 时间用<b>绝对时间</b>不用倒计时——倒计时会随抓取时间过期说谎，绝对时间永远准。</para>
///
/// <para>为什么是「条形在前」：托盘提示是**比例字体 + 会自动折行**的窄条，唯一能稳定对齐的做法
/// 是把定宽的条形放行首（每行都是 8 个等宽字形）→ 条形列 / 百分比列 / 标签列三列天然对齐。</para>
///
/// <para>约束与取舍（都是实测踩出来的）：</para>
/// <list type="bullet">
/// <item><b>Shell 提示会按词自动折行</b>（折行红线约 50 个半角字符），条形是「不可断词」，
/// 超宽行会被拦腰折断 → 行宽预算 ≤ 47 半角，宁可一行一个窗口；</item>
/// <item><b>NotifyIcon.Text 上限 127 字符</b>（.NET 6+；超长直接抛异常）→ 拼接后必须截断兜底；
/// 全预警的最坏组合放不下「旧数据」标记时就整体不加，绝不截断正文；</item>
/// <item>多行靠 <c>\n</c>：系统托盘自带按钮（网络 / 输入法）的提示文字就是多行 szTip；</item>
/// <item>「■□」等宽成对（实测同一推进宽度，只是视觉重量不均），「⚠」= 该窗口剩余 ≤ 10%。</item>
/// </list>
/// </summary>
public static class TrayUsageFormatter
{
    /// <summary>NotifyIcon.Text 的硬上限（.NET 6+ 超长抛异常，见微软 breaking change 文档）。</summary>
    public const int MaxTooltipChars = 127;

    /// <summary>剩余百分比 ≤ 此值时加「⚠」预警（与仪表盘卡片的阈值一致）。</summary>
    public const double WarnRemainingPercent = 10;

    private const int BarSegments = 8;
    private const char BarFilled = '■';
    private const char BarEmpty = '□';
    private const char Warn = '⚠';

    /// <summary>用量条：8 格，按已用百分比填充。定宽字形放行首才能让三列对齐。</summary>
    public static string BuildBar(double? usedPercent)
    {
        if (usedPercent is null)
        {
            return new string(BarEmpty, BarSegments);
        }

        var clamped = Math.Min(100, Math.Max(0, usedPercent.Value));
        var filled = (int)Math.Round(clamped / 100 * BarSegments, MidpointRounding.AwayFromZero);
        return new string(BarFilled, filled) + new string(BarEmpty, BarSegments - filled);
    }

    /// <summary>
    /// Credits 大整数的短格式（与插件 JS 的 formatCredits 同规则）：1.8B / 340M / 12.3K / 9999。
    /// </summary>
    public static string FormatCredits(double value)
    {
        var abs = Math.Abs(value);
        if (abs >= 1e9)
        {
            return (value / 1e9).ToString(abs >= 1e10 ? "0" : "0.0", CultureInfo.InvariantCulture) + "B";
        }

        if (abs >= 1e6)
        {
            return (value / 1e6).ToString(abs >= 1e7 ? "0" : "0.0", CultureInfo.InvariantCulture) + "M";
        }

        if (abs >= 1e4)
        {
            return (value / 1e3).ToString(abs >= 1e5 ? "0" : "0.0", CultureInfo.InvariantCulture) + "K";
        }

        return Math.Round(value, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>「旧数据 12:34」（取数失败回退旧数据时的标记，放不下时 <see cref="Compose"/> 会退化）。</summary>
    public static string FormatStaleNote(DateTimeOffset updatedAt) =>
        "旧数据 " + updatedAt.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// 用量快照 → 多行文字块（每个额度窗口一行；错误行追加在后）。
    /// 旧数据标记不进块里——由 <see cref="Compose"/> 拼接时按 127 预算取舍。
    /// </summary>
    /// <param name="providers">有数据的 provider（取数成功的 + 回退的旧数据）。</param>
    /// <param name="now">当前时间（决定重置时间显示「时刻」还是「日期」）。</param>
    /// <param name="errors">取数失败的行（调用方带好 provider 前缀，如「MiniMax：请求失败」）。</param>
    public static string FormatBlock(
        IReadOnlyList<UsageProvider> providers,
        DateTimeOffset now,
        IReadOnlyList<string>? errors = null)
    {
        var lines = new List<string>();

        foreach (var provider in providers)
        {
            foreach (var window in provider.Windows)
            {
                lines.Add(FormatRow(provider, window, now));
            }
        }

        if (errors is not null)
        {
            foreach (var error in errors)
            {
                if (!string.IsNullOrWhiteSpace(error))
                {
                    lines.Add(error.Trim());
                }
            }
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    /// 模式行 + 用量块 + 旧数据标记 → 托盘提示文字（多行；硬截断到 127 字符兜底）。
    /// 旧数据标记按预算逐级退化：「旧数据 12:34」→「旧数据」→ 不加。
    /// </summary>
    public static string Compose(string modeLine, string? usageBlock, string? staleNote = null)
    {
        var text = string.IsNullOrWhiteSpace(usageBlock)
            ? modeLine ?? string.Empty
            : (modeLine ?? string.Empty) + "\n" + usageBlock.Trim();

        if (!string.IsNullOrWhiteSpace(staleNote))
        {
            foreach (var candidate in new[] { staleNote!.Trim(), "旧数据" })
            {
                if (text.Length + 1 + candidate.Length <= MaxTooltipChars)
                {
                    text += "\n" + candidate;
                    break;
                }
            }
        }

        return text.Length <= MaxTooltipChars ? text : text[..(MaxTooltipChars - 1)] + "…";
    }

    // ---- 内部 -----------------------------------------------------------------

    /// <summary>一个额度窗口一行：「■■■■■■■■  100% MiniMax 5h 12:34重置 ⚠」。</summary>
    private static string FormatRow(UsageProvider provider, UsageWindow window, DateTimeOffset now)
    {
        var label = string.IsNullOrEmpty(window.Label)
            ? provider.Name
            : provider.Name + " " + window.Label;

        var row = BuildBar(window.UsedPercent)
            + " " + FormatPercentField(window.UsedPercent) + "% "
            + label;

        if (provider.RemainingCredits is not null)
        {
            row += " 剩 " + FormatCredits(provider.RemainingCredits.Value);
        }

        if (FormatResetTail(window, now) is { } tail)
        {
            row += " " + tail;
        }

        if (IsLow(window))
        {
            row += " " + Warn;
        }

        return row;
    }

    /// <summary>
    /// 重置尾巴：「12:34重置」「12-01重置」「12-31到期」。
    /// 24 小时内的重置显示时刻（今天的事说钟点更直观），更远的显示日期；MiMo 周期结束显示「到期」。
    /// </summary>
    private static string? FormatResetTail(UsageWindow window, DateTimeOffset now)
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

    /// <summary>百分比右对齐到 3 字符（" 38" / "100"）→ 「100%」行的标签列不偏移。</summary>
    private static string FormatPercentField(double? percent) =>
        percent is null
            ? " —"
            : Math.Round(percent.Value, MidpointRounding.AwayFromZero)
                .ToString("0", CultureInfo.InvariantCulture).PadLeft(3);

    /// <summary>额度将尽：剩余百分比 ≤ 10%（仪表盘卡片同阈值）。</summary>
    private static bool IsLow(UsageWindow window) =>
        window.RemainingPercent is { } remaining && remaining <= WarnRemainingPercent;
}
