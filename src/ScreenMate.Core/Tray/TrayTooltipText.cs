using System.Globalization;

namespace ScreenMate.Core.Tray;

/// <summary>
/// 托盘信息区的纯文本排版（docs/design/29）。
///
/// <para><b>为什么在 Core</b>：托盘提示是 App 层 UI，但「怎么排」是可测纯逻辑
/// （AGENTS.md：App 层不写可测逻辑）。</para>
///
/// <para><b>排版目标</b>：系统托盘 tooltip 是 shell 画的<b>比例字体纯文本</b>，
/// 列宽不可控 → 「像素级严格对齐」在系统 tooltip 内不可能（docs/archive/24 实测）。
/// 能做到的是「<b>用等宽字形把关键列钉住</b>」：
/// <list type="bullet">
/// <item><b>条形列</b>：用 <c>=</c>(U+003D) + <c>−</c>(U+2212，数学减号) 两种字形。
/// 实测（2026-12-04，GDI 9pt，四种候选字体 Segoe UI / Segoe UI Variable Text / MS Shell Dlg 2 / Tahoma）
/// 这一对<b>全部等宽</b>（advance 8.21 / 8.73px，与字体无关）→ 8 格条形总宽恒定 → 列严格对齐。
/// ⚠️ <b>不能用 ASCII 连字符 <c>-</c>(U+002D)</b>：它比 <c>=</c> 窄 3.4~4.4px/字形
/// （Segoe UI 4.80 vs 8.21）→ 条形总宽随填充量浮动 27px → 后面几列歪掉。
/// 也不能用 <c>■</c>(U+25A0)+<c>□</c>(U+25A1)（差 3.09px/字形，v1.5.0「三类信息都对不齐」的元凶）、
/// <c>█</c>+<c>░</c>(U+2591)（Segoe UI Variable Text 下差 1px/字形）、
/// <c>█</c>+<c>▒</c>(U+2592)（虽然等宽，但块状字形太占地方、看著笨重）。</item>
/// <item><b>百分比列</b>：数字右对齐到 3 字符（<c>100%</c> / <c> 43%</c>），
/// 数字本身是等宽数字（tabular）→ 数字列对齐；紧跟的 <c>%</c> 比数字宽（9.82px vs 6.47px）
/// → <c>%</c> 号本身有 ≤2.4px 残差，这是比例字体的天花板。</item>
/// <item><b>厂商名/标题列</b>：字母宽度不等（M 10.78 / i 2.91）→ 用空格补只能近似，
/// <b>不补</b>（自然流）。纯文本方案的天花板就在这里。</item>
/// </list></para>
///
/// <para><b>行模型</b>：条形行 = <c>条形 百分比 标题 标签 文本</c>。
/// <b>标题放在条形之后</b>——放前面的话，不同分区的标题长度会把条形列顶歪，
/// 钉住条形列就白钉了。标题只挂在<b>该分区第一行</b>（后续行不重复）→ 省字符，
/// 127 字符预算下这很关键。</para>
///
/// <para><b>三条硬约束（实测）</b>：
/// <list type="bullet">
/// <item><b>总长 ≤ 127 字符</b>：<c>NotifyIcon.Text</c> 上限（.NET 6+ 超长直接抛异常；
/// .NET Framework 是 63）。→ 装不下时按优先级丢尾部行并标 <c>…</c>。</item>
/// <item><b>单行 ≤ 47 半角字符</b>：shell 提示按词自动折行（红线约 50 半角字符），
/// 超宽行会被拦腰折断、条形这种不可断词会被甩到下一行 → 布局散架。</item>
/// <item><b>多行靠 <c>\n</c></b>：系统托盘自带按钮（网络 / 输入法）的 szTip 就是多行文本
/// （v1.5.0 真机确认）。</item>
/// </list></para>
/// </summary>
public static class TrayTooltipText
{
    /// <summary>NotifyIcon.Text 的硬上限（.NET 6+ 超长抛异常，见微软 breaking change 文档）。</summary>
    public const int MaxChars = 127;

    /// <summary>单行半角字符预算（shell 折行红线约 50，留 3 字符余量）。</summary>
    public const int MaxLineWidth = 47;

    /// <summary>条形格数（8 格：10 格会超单行宽度预算）。</summary>
    public const int BarSegments = 8;

    /// <summary>条形「已用」字形（等号 U+003D）。</summary>
    public const char BarFilled = '=';

    /// <summary>条形「剩余」字形（数学减号 U+2212，与 <see cref="BarFilled"/> 等宽）。</summary>
    public const char BarEmpty = '\u2212';

    /// <summary>低额度标记（渲染成彩色 emoji，只影响行尾、不影响列对齐）。</summary>
    public const char LowMarker = '⚠';

    /// <summary>截断/溢出标记。</summary>
    public const char OverflowMarker = '…';

    /// <summary>全角（CJK）字符算 2 个半角单位。</summary>
    private const int FullWidthUnits = 2;

    /// <summary>
    /// 拼装托盘提示文字：模式行 + 各分区的条目行。
    ///
    /// <para><b>优先级</b>：模式行永远保留（它说明当前状态）；
    /// 其余行按分区顺序依次装入，装不下就丢尾部并标 <c>…</c>。</para>
    ///
    /// <param name="modeLine">模式行（如「ScreenMate — 正常模式」）。</param>
    /// <param name="sections">分区快照（顺序 = 发布顺序）。</param>
    /// <returns>可直接写进 <c>NotifyIcon.Text</c> 的文字（≤ <see cref="MaxChars"/> 字符）。</returns>
    public static string Compose(string modeLine, IReadOnlyList<TrayInfoSection> sections)
    {
        var head = string.IsNullOrWhiteSpace(modeLine) ? string.Empty : modeLine.Trim();
        var lines = BuildLines(sections);

        var result = new List<string>();
        var budget = MaxChars;

        if (head.Length > 0)
        {
            result.Add(head);
            budget -= head.Length + 1; // 换行符
        }

        var dropped = false;

        foreach (var line in lines)
        {
            var cost = line.Length + 1; // 换行符
            if (cost > budget)
            {
                dropped = true;
                break;
            }

            result.Add(line);
            budget -= cost;
        }

        if (dropped)
        {
            // 省略号**单独占一行**，不挂在最后一行行尾：
            // 挂在行尾会被读成「最后一行被截断了」，而实际含义是「后面还有行被丢掉了」——
            // 两者对用户含义完全不同（真机截图验出：插件的第 2 个条目被挤掉，
            // 显示成「现在 12:11:19…」，看着像时间被截断）。
            // 需要腾出空间时，从最后一行尾部截（宁可截内容，也不能没有提示）。
            var marker = OverflowMarker.ToString();
            var markerCost = marker.Length + 1; // 换行符

            if (budget >= markerCost)
            {
                result.Add(marker);
            }
            else
            {
                // 空间不够：从最后一行尾部截字符腾出位置。
                var last = result[^1];
                var need = markerCost - budget;
                var keep = Math.Max(0, last.Length - need);
                result[^1] = last[..keep] + marker;
            }
        }

        var text = string.Join("\n", result);
        return text.Length <= MaxChars ? text : text[..(MaxChars - 1)] + OverflowMarker;
    }

    /// <summary>
    /// 分区快照 → 行列表（不含模式行）。纯逻辑，便于单测排版细节。
    /// </summary>
    public static IReadOnlyList<string> BuildLines(IReadOnlyList<TrayInfoSection> sections)
    {
        var lines = new List<string>();
        var notes = new List<string>();

        foreach (var section in sections)
        {
            if (section is null)
            {
                continue;
            }

            var title = string.IsNullOrWhiteSpace(section.Title) ? null : section.Title.Trim();

            // 分区级备注（「旧数据 12:34」）：多个分区可能带同一句 → 去重，最后统一放一行。
            if (!string.IsNullOrWhiteSpace(section.Note)
                && !notes.Contains(section.Note.Trim(), StringComparer.Ordinal))
            {
                notes.Add(section.Note.Trim());
            }

            // 分区级错误（取数彻底失败）：单独一行，不带条形。
            if (!string.IsNullOrWhiteSpace(section.Error))
            {
                lines.Add(TruncateLine(section.Error.Trim()));
                continue;
            }

            var first = true;
            foreach (var entry in section.Entries)
            {
                if (entry is null)
                {
                    continue;
                }

                // 分区标题只挂在该分区的第一行后面（后续行不重复标题）。
                var lineTitle = first ? title : null;
                first = false;

                lines.Add(entry.HasBar
                    ? ComposeBarLine(lineTitle, entry)
                    : ComposeTextLine(lineTitle, entry.SafeLabel, entry.Text, entry.Low ? LowMarker.ToString() : null));
            }
        }

        foreach (var note in notes)
        {
            lines.Add(TruncateLine(note));
        }

        return lines;
    }

    /// <summary>
    /// 带条形的一行：「===−−−−−  43% MiniMax 5h 17:14重置」。
    /// </summary>
    private static string ComposeBarLine(string? title, TrayInfoEntry entry)
    {
        var line = BuildBar(entry.Percent) + " " + FormatPercentField(entry.Percent) + "%";

        if (!string.IsNullOrWhiteSpace(title))
        {
            line += " " + title.Trim();
        }

        line += " " + entry.SafeLabel;

        if (!string.IsNullOrWhiteSpace(entry.Text))
        {
            line += " " + entry.Text.Trim();
        }

        if (entry.Low)
        {
            line += " " + LowMarker;
        }

        return TruncateLine(line);
    }

    /// <summary>
    /// 纯文本一行（没有百分比）：「本机时间: 现在 10:12:03」。
    /// </summary>
    private static string ComposeTextLine(string? title, string? label, string? text, string? suffix)
    {
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(title))
        {
            parts.Add(title.Trim() + ":");
        }

        if (!string.IsNullOrWhiteSpace(label))
        {
            parts.Add(label.Trim());
        }

        if (!string.IsNullOrWhiteSpace(text))
        {
            parts.Add(text.Trim());
        }

        if (!string.IsNullOrWhiteSpace(suffix))
        {
            parts.Add(suffix.Trim());
        }

        return TruncateLine(string.Join(" ", parts));
    }

    /// <summary>
    /// 用量条：8 格，按已用百分比填充。<c>=</c>/<c>−</c> 等宽 → 总宽恒定。
    /// </summary>
    public static string BuildBar(double? usedPercent)
    {
        var clamped = usedPercent is null
            ? 0
            : Math.Min(100, Math.Max(0, usedPercent.Value));

        var filled = (int)Math.Round(clamped / 100 * BarSegments, MidpointRounding.AwayFromZero);
        filled = Math.Clamp(filled, 0, BarSegments);

        return new string(BarFilled, filled) + new string(BarEmpty, BarSegments - filled);
    }

    /// <summary>
    /// 百分比字段：右对齐到 3 字符（<c>100%</c> / <c> 43%</c> / <c>  —</c>）。
    /// 数字是等宽数字 → 数字列对齐。
    /// </summary>
    public static string FormatPercentField(double? percent)
    {
        if (percent is null)
        {
            return "  —";
        }

        var value = Math.Round(Math.Clamp(percent.Value, 0, 100), MidpointRounding.AwayFromZero)
            .ToString("0", CultureInfo.InvariantCulture);

        return value.PadLeft(3);
    }

    /// <summary>
    /// 估算一行的显示宽度（半角字符数）：ASCII 算 1，CJK 算 2。
    /// 用于判断这一行会不会被 shell 折断。
    /// </summary>
    public static int EstimateWidth(string line)
    {
        var units = 0;
        foreach (var ch in line)
        {
            units += IsFullWidth(ch) ? FullWidthUnits : 1;
        }

        return units;
    }

    /// <summary>
    /// 截断超宽的行（避免 shell 拦腰折断把条形甩到下一行）。
    /// 按<b>显示宽度</b>截（不是字符数），CJK 字符不会被切半。
    /// </summary>
    public static string TruncateLine(string line)
    {
        if (EstimateWidth(line) <= MaxLineWidth)
        {
            return line;
        }

        var units = 0;
        var length = 0;
        foreach (var ch in line)
        {
            var w = IsFullWidth(ch) ? FullWidthUnits : 1;
            if (units + w > MaxLineWidth - 1)
            {
                break;
            }

            units += w;
            length++;
        }

        return length <= 0 ? OverflowMarker.ToString() : line[..length] + OverflowMarker;
    }

    /// <summary>是不是全角字符（CJK / 全角标点）。</summary>
    private static bool IsFullWidth(char ch)
    {
        // CJK 统一表意文字、假名、谚文、全角标点、汉字扩展。
        return (ch >= 'ᄀ' && ch <= 'ᅟ')   // 韩文字母
            || (ch >= '⺀' && ch <= '⻿')   // CJK 偏旁
            || (ch >= '　' && ch <= '〿')   // CJK 符号与标点
            || (ch >= '぀' && ch <= 'ヿ')   // 日文假名
            || (ch >= '㐀' && ch <= '䶿')   // CJK 扩展 A
            || (ch >= '一' && ch <= '鿿')   // CJK 统一表意文字
            || (ch >= '＀' && ch <= '￯');  // 全角 ASCII / 半角片假名
    }
}
