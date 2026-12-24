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
/// <item><b>条形列</b>：用 <c>=</c>(U+003D) + <c>−</c>(U+2212，数学减号) + <c>&gt;</c>(U+003E) 三种字形。
/// 实测（2026-12-04，GDI 9pt，四种候选字体 Segoe UI / Segoe UI Variable Text / MS Shell Dlg 2 / Tahoma）
/// 这三个<b>全部等宽</b>（advance 8.21 / 8.73px，与字体无关）→ 条形总宽恒定 → 列严格对齐。
/// ⚠️ <b>不能用 ASCII 连字符 <c>-</c>(U+002D)</b>：它比 <c>=</c> 窄 3.4~4.4px/字形
/// （Segoe UI 4.80 vs 8.21）→ 条形总宽随填充量浮动 27px → 后面几列歪掉。
/// 也不能用 <c>■</c>(U+25A0)+<c>□</c>(U+25A1)（差 3.09px/字形，v1.5.0「三类信息都对不齐」的元凶）、
/// <c>█</c>+<c>░</c>(U+2591)（Segoe UI Variable Text 下差 1px/字形）、
/// <c>█</c>+<c>▒</c>(U+2592)（虽然等宽，但块状字形太占地方、看著笨重）。
/// <c>&gt;</c> 与 <c>=</c>/<c>−</c> 严格等宽（实测 8.21 / 8.21 / 8.21，MS Shell Dlg 2 8.73 ×3）→
/// 可以安全地当「正在消耗的那一格」的标记用（2026-12-05 用户要求：
/// 格子要吃满一格才变 <c>=</c>，看不出「这一格正在被消耗」）。</item>
/// <item><b>百分比列</b>：<b>两位补零</b>（<c>06%</c> / <c>43%</c> / <c>99%</c>）→
/// 数字本身是等宽数字（tabular）→ 数字列严格对齐；紧跟的 <c>%</c> 比数字宽（9.82px vs 6.47px）
/// → <c>%</c> 号本身有 ≤2.4px 残差，这是比例字体的天花板。
/// <b>用光（100%）写成 <c>--%</c></b>：占满两位数字的宽度 → 整列恒为「2 字符 + %」。
/// 代价：该行比其它行窄 ≈3.3px（ASCII 连字符 4.80px vs 数字 6.47px），
/// 与 <c>%</c> 号的残差同量级，肉眼不可见。</item>
/// <item><b>厂商名/标题列</b>：按<b>最宽的厂商名</b>用空格补齐（2026-12-05 用户要求），
/// 让厂商名后面的标签列近似对齐。字母宽度不等（M 10.78 / i 2.91）→ 补空格只能<b>近似</b>对齐，
/// 不是像素级对齐（纯文本方案的天花板）。</item>
/// </list></para>
///
/// <para><b>行模型</b>：条形行 = <c>条形 百分比 标题 标签 文本</c>。
/// <b>标题放在条形之后</b>——放前面的话，不同分区的标题长度会把条形列顶歪，
/// 钉住条形列就白钉了。
/// <b>标题按最宽的厂商名补空格</b>（2026-12-05 用户要求）→ 标签列近似对齐；
/// 补的是空格（半角单位），比例字体下只是近似，不是像素级对齐。
/// <b>标题在分区的每一行都重复</b>（2026-12-04 用户要求）：同一家厂商有多个额度窗口时
/// （MiniMax 的 5h + 周），每一行都必须写全厂商名，否则第二行看不出归属谁。
/// 代价是字符预算更紧（127 字符）→ 满载时仍按「丢尾部行 + 标 <c>…</c>」处理。</para>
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

    /// <summary>条形格数（12 格；2026-12-24 从 8 格提高：进度/时间刻度更平滑，去掉重置文案后宽度预算充裕）。</summary>
    public const int BarSegments = 12;

    /// <summary>条形「已用」字形（等号 U+003D）。</summary>
    public const char BarFilled = '=';

    /// <summary>条形「剩余」字形（数学减号 U+2212，与 <see cref="BarFilled"/> 等宽）。</summary>
    public const char BarEmpty = '\u2212';

    /// <summary>
    /// 条形「正在消耗」字形（大于号 U+003E，与 <see cref="BarFilled"/> / <see cref="BarEmpty"/> 严格等宽）。
    /// 用在「还没吃满、但正在被消耗」的那一格上 → 看得出当前消耗到哪一格。
    /// </summary>
    public const char BarPartial = '>';

    /// <summary>
    /// 条形「时间进度」标记（竖线 U+007C，2026-12-24 用户要求）。
    /// <para><b>不是格子字形</b>：它是<b>插入</b>到 <see cref="BarSegments"/> 格之间的第 N+1 个字符（不替换格子）：
    /// 用量在标记右边 = 用得比时间快。字宽与 <c>=</c> 不同（2.87 vs 8.21px，9pt Segoe UI）——
    /// 没有时间进度的行用空格占位（3.29px）→ 列宽差 ≤0.42px（Tahoma ≤0.84px），不可见。
    /// 不用 <c>│</c>(U+2502)：9.35 / 8.50px，既不逼近 8.21 也不与空格等宽。</para>
    /// </summary>
    public const char BarTimeMarker = '|';

    /// <summary>没有时间进度时的占位（空格，宽度逼近 <see cref="BarTimeMarker"/>）。</summary>
    public const char BarTimePlaceholder = ' ';

    // 注：低额度（TrayInfoEntry.Low）**不再在托盘文字里画标记**
    // （2026-12-24 用户要求：任何情况下都不要行尾 `⚠`）——系统 tooltip 里那个符号是彩色 emoji，
    // 既多余又抢眼。`Low` 字段保留在模型 / 桥协议里（数据没丢），只是不参与排版。

    /// <summary>百分比单元格里数字部分的宽度（2 字符 = 两位补零）。</summary>
    public const int PercentFieldWidth = 2;

    /// <summary>
    /// 「额度用光」的百分比数字部分（占满 <see cref="PercentFieldWidth"/> 字符宽）。
    /// 用 ASCII 连字符，保证宽度与两位数字一致 → 百分比列不会歪。
    /// </summary>
    public const string ExhaustedPercentField = "--";

    /// <summary>
    /// 没有百分比时的占位（占满 <see cref="PercentFieldWidth"/> 字符宽）。
    /// 正常走不到：没有百分比就没有条形行（条目会走纯文本行）。
    /// </summary>
    public const string UnknownPercentField = "??";

    /// <summary>截断/溢出标记。</summary>
    public const char OverflowMarker = '…';

    /// <summary>全角（CJK）字符算 2 个半角单位。</summary>
    private const int FullWidthUnits = 2;

    /// <summary>
    /// 拼装托盘提示文字：各分区的条目行。
    ///
    /// <para><b>没有模式行</b>（2026-12-04 用户决定）：原先第一行是「ScreenMate — 接管模式已启用」，
    /// 但托盘图标本身就分接管 / 空闲两套图 → 当前模式已经一眼可辨，
    /// 再写一遍既冗余又吃字符（127 上限）。删掉后全部预算都给内容行。</para>
    ///
    /// <para><b>优先级</b>：按分区顺序依次装入，装不下就丢尾部并标 <c>…</c>。</para>
    ///
    /// <para><b>厂商名补空格是「锦上添花」，内容才是必须保留的</b>（2026-12-05）：
    /// 补空格会占字符预算 → 可能把整行内容挤掉。
    /// 所以先按补齐排一次，<b>如果补齐导致丢行，就退回不补齐</b>（保留内容优先于对齐）。</para>
    ///
    /// <param name="sections">分区快照（顺序 = 发布顺序）。</param>
    /// <returns>可直接写进 <c>NotifyIcon.Text</c> 的文字（≤ <see cref="MaxChars"/> 字符）；
    /// 没有内容时返回空字符串（占位文案由调用方决定）。</returns>
    public static string Compose(IReadOnlyList<TrayInfoSection> sections)
    {
        var padded = Assemble(BuildLines(sections, MeasureTitleColumn(sections)), out var paddedKept, out var paddedDropped);

        if (!paddedDropped)
        {
            return padded;
        }

        // 补齐把内容挤掉了 → 退回「不补齐」再排一次。
        var plain = Assemble(BuildLines(sections, 0), out var plainKept, out _);

        // 谁留下的内容多就用谁；一样多时用补齐版（对齐是锦上添花）。
        return plainKept > paddedKept ? plain : padded;
    }

    /// <summary>
    /// 按字符预算装入行（装不下丢尾部并标 <c>…</c>）。
    /// </summary>
    /// <param name="lines">候选行。</param>
    /// <param name="kept">实际装入的行数。</param>
    /// <param name="dropped">是否有行被丢掉。</param>
    private static string Assemble(IReadOnlyList<string> lines, out int kept, out bool dropped)
    {
        var result = new List<string>();
        var budget = MaxChars;

        dropped = false;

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

        kept = result.Count;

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
    /// 分区快照 → 行列表（厂商名按最宽的补空格）。纯逻辑，便于单测排版细节。
    /// </summary>
    public static IReadOnlyList<string> BuildLines(IReadOnlyList<TrayInfoSection> sections) =>
        BuildLines(sections, MeasureTitleColumn(sections));

    /// <summary>
    /// 分区快照 → 行列表。
    ///
    /// <param name="sections">分区快照。</param>
    /// <param name="titleColumn">厂商名列的宽度（半角单位）；0 = 不补空格（自然流）。</param>
    public static IReadOnlyList<string> BuildLines(IReadOnlyList<TrayInfoSection> sections, int titleColumn)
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

            foreach (var entry in section.Entries)
            {
                if (entry is null)
                {
                    continue;
                }

                // 分区标题（厂商名）**每一行都写全**：
                // 同一家厂商有多个额度窗口时（MiniMax 的 5h + 周），
                // 第二行省略厂商名就看不出这条数据属于谁（2026-12-04 用户反馈）。
                lines.Add(entry.HasBar
                    ? ComposeBarLine(title, entry, titleColumn)
                    : ComposeTextLine(title, entry.SafeLabel, entry.Text));
            }
        }

        foreach (var note in notes)
        {
            lines.Add(TruncateLine(note));
        }

        return lines;
    }

    /// <summary>
    /// 带条形的一行：「===>−−−− 43% MiniMax 5h 17:14重置」/（有时间进度时）
    /// 「===|>−−−− 43% MiniMax 5h 17:14重置」。
    ///
    /// <para><b>标题列按最宽的厂商名补空格</b>（2026-12-05 用户要求）：
    /// 厂商名短的那几行补上空格 → 后面的标签列（5h / 月 / …）近似对齐。</para>
    /// </summary>
    private static string ComposeBarLine(string? title, TrayInfoEntry entry, int titleColumn)
    {
        var line = BuildBarField(entry.Percent, entry.ElapsedPercent) + " " + FormatPercentField(entry.Percent);

        if (titleColumn > 0)
        {
            // 没有标题的行也占住这一列 → 标签列仍然对齐。
            line += " " + PadToWidth(string.IsNullOrWhiteSpace(title) ? null : title.Trim(), titleColumn);
        }
        else if (!string.IsNullOrWhiteSpace(title))
        {
            line += " " + title.Trim();
        }

        line += " " + entry.SafeLabel;

        if (!string.IsNullOrWhiteSpace(entry.Text))
        {
            line += " " + entry.Text.Trim();
        }

        // 行尾不再挂任何标记（`Low` / 用光一律不画，2026-12-24 用户要求）。
        return TruncateLine(line);
    }

    /// <summary>
    /// 纯文本一行（没有百分比）：「本机时间: 现在 10:12:03」。
    /// </summary>
    private static string ComposeTextLine(string? title, string? label, string? text)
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

        return TruncateLine(string.Join(" ", parts));
    }

    /// <summary>
    /// 用量条：<see cref="BarSegments"/> 格，按已用百分比填充。<c>=</c>/<c>−</c>/<c>&gt;</c> 等宽 → 总宽恒定。
    ///
    /// <para><b>「正在消耗的那一格」用 <c>&gt;</c> 标出</b>（2026-12-05 用户要求）：
    /// 格子要吃满一格才变成 <c>=</c> → 中间状态看不出「正消耗到哪一格」。
    /// 现在把「已经吃满的格子」画成 <c>=</c>、<b>「正在被消耗的那一格」画成 <c>&gt;</c></b>、
    /// 还没动的画成 <c>−</c> → 条形连续地显示当前进度。</para>
    ///
    /// <para>百分比先四舍五入成整数再算格子 → 条形与百分比单元格讲同一个故事
    /// （99.6% → 百分比写 <c>--%</c>（用光），条形同时满格，不会出现
    /// 「数字说用光、条形还差一格」的矛盾）。</para>
    /// </summary>
    public static string BuildBar(double? usedPercent)
    {
        var clamped = usedPercent is null
            ? 0
            : Math.Min(100, Math.Max(0, usedPercent.Value));

        // 与 FormatPercentField 用同一个取整值 → 条形与百分比永远一致。
        var percent = Math.Clamp((int)Math.Round(clamped, MidpointRounding.AwayFromZero), 0, 100);

        var exact = percent / 100.0 * BarSegments;
        var full = (int)Math.Floor(exact);

        // 余量 ≈ 0 → 正好落在格边界 → 没有「正在消耗」的格子。
        var rest = exact - full;
        var hasPartial = rest > 1e-6 && full < BarSegments;

        var bar = new string(BarFilled, full);

        if (hasPartial)
        {
            bar += BarPartial;
        }

        bar += new string(BarEmpty, BarSegments - full - (hasPartial ? 1 : 0));

        return bar;
    }

    /// <summary>
    /// 条形字段（<b>恒 N+1 字符宽</b>）= <see cref="BarSegments"/> 格用量条形 + 时间进度标记。
    ///
    /// <para><b>时间进度标记</b>（2026-12-24 用户要求）：按 <paramref name="elapsedPercent"/>
    /// 在格边界（<c>round(elapsed/100 × BarSegments)</c>，钳 0..BarSegments）<b>插入</b>一个 <c>|</c>（不替换格子）；
    /// 没有时间进度（null）写空格占位 → 后面几列（百分比 / 标题）仍然对齐。
    /// 宽度账：<c>|</c> 2.87px vs 空格 3.29px（9pt Segoe UI）→ 行间列宽差 ≤0.42px，不可见。</para>
    /// </summary>
    public static string BuildBarField(double? usedPercent, double? elapsedPercent)
    {
        var bar = BuildBar(usedPercent);

        if (elapsedPercent is null)
        {
            return bar + BarTimePlaceholder;
        }

        var clamped = Math.Clamp(elapsedPercent.Value, 0, 100);
        var index = Math.Clamp(
            (int)Math.Round(clamped / 100.0 * BarSegments, MidpointRounding.AwayFromZero),
            0,
            BarSegments);

        return bar[..index] + BarTimeMarker + bar[index..];
    }

    /// <summary>
    /// 用量已经用光（四舍五入到 100%）：与 <see cref="FormatPercentField"/> 写 <c>--%</c>
    /// 以及 <see cref="BuildBar"/> 满格 <see cref="BarSegments"/> 格用同一个取整值 → 三个地方讲同一个故事。
    /// </summary>
    public static bool IsExhausted(double? percent) =>
        percent is not null
        && Math.Round(Math.Clamp(percent.Value, 0, 100), MidpointRounding.AwayFromZero) >= 100;

    /// <summary>
    /// 厂商名/标题列的宽度（半角单位）= 所有分区标题里最宽的那个。
    /// 没有标题 → 0（这一列不存在）。
    /// </summary>
    public static int MeasureTitleColumn(IReadOnlyList<TrayInfoSection> sections)
    {
        var width = 0;

        foreach (var section in sections)
        {
            if (section is null || string.IsNullOrWhiteSpace(section.Title))
            {
                continue;
            }

            width = Math.Max(width, EstimateWidth(section.Title.Trim()));
        }

        return width;
    }

    /// <summary>
    /// 用空格把文本补到指定的显示宽度（半角单位；CJK 算 2）。
    /// 已经够宽 → 原样返回。
    /// </summary>
    public static string PadToWidth(string? text, int width)
    {
        var value = text ?? string.Empty;
        var current = EstimateWidth(value);

        return current >= width ? value : value + new string(' ', width - current);
    }

    /// <summary>
    /// 百分比单元格（<b>含 <c>%</c> 号，恒 3 字符</b>）：
    /// <c>43%</c> / <c>06%</c> / <c>00%</c> / <c>--%</c>（用光）/ <c>??%</c>（没有百分比）。
    ///
    /// <para><b>两位补零</b>而不是右对齐补空格：空格在前会让「 43%」与「43%」的起始位置不同，
    /// 两位补零让整列从同一起点开始（2026-12-04 用户要求）。
    /// <b>用光写 <c>--%</c></b>：占满两位数字的宽度 → 列宽恒定；不用 <c>100%</c> 是因为它多一个数字。</para>
    /// </summary>
    public static string FormatPercentField(double? percent)
    {
        if (percent is null)
        {
            return UnknownPercentField + "%";
        }

        // 四舍五入后到 100 → 当作「用光」（99.6% 与 100% 在整数量级上没有区别，
        // 而条形此时也已经是满格）。
        if (IsExhausted(percent))
        {
            return ExhaustedPercentField + "%";
        }

        var value = Math.Round(Math.Clamp(percent.Value, 0, 100), MidpointRounding.AwayFromZero);

        // 补零到固定宽度（PercentFieldWidth = 2）→ 整列的数字起点一致。
        var digits = value.ToString("0", CultureInfo.InvariantCulture).PadLeft(PercentFieldWidth, '0');

        return digits + "%";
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
