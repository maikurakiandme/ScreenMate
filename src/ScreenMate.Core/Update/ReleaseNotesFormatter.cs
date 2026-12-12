namespace ScreenMate.Core.Update;

/// <summary>
/// 更新说明的**显示前清洗**（纯逻辑，有单测）：把随包 CHANGELOG 的 Markdown 原文
/// 变成适合设置窗「关于」页展示的纯文本。
///
/// <para><b>为什么不直接渲染 Markdown</b>：设置窗是 TextBlock 纯文本展示，
/// 引渲染器等于为一个说明区加依赖；而裸着的 <c>**</c> / <c>[]()</c> 语法又很难读。
/// 这里只做「去掉标记、保留结构」的最小转换。</para>
///
/// <para>规则：<c># 标题</c> 保留文字；<c>**粗体**</c> / <c>`代码`</c> 去标记；
/// <c>[文字](链接)</c> 只留文字；引用行（<c>&gt;</c>）去掉行首符号；分隔线转成一行横线。</para>
/// </summary>
public static class ReleaseNotesFormatter
{
    /// <summary>
    /// 抽出**最新一次**的更新说明：CHANGELOG 里第一个版本段（含它的标题行）到下一个版本段之前。
    ///
    /// <para>「关于」页只展示这一段（2026-12-12 用户要求）：整份 CHANGELOG 连前言带历史全倒给用户，
    /// 既长又把内部注记暴露了出去。</para>
    /// </summary>
    /// <param name="changelog">CHANGELOG 原文。</param>
    /// <returns>最新一个版本段；没有版本段就返回全文（去首尾空白）。</returns>
    public static string LatestSection(string? changelog)
    {
        var text = (changelog ?? string.Empty).Replace("\r\n", "\n");

        var heading = System.Text.RegularExpressions.Regex.Match(text, "(?m)^## .+$");
        if (!heading.Success)
        {
            return text.Trim();
        }

        var next = text.IndexOf("\n## ", heading.Index + 1, StringComparison.Ordinal);
        var section = next > 0 ? text[heading.Index..next] : text[heading.Index..];
        return section.Trim();
    }

    /// <summary>清洗一份 Markdown 更新说明。</summary>
    /// <param name="markdown">Markdown 原文。</param>
    /// <returns>适合纯文本展示的文本。</returns>
    public static string Normalize(string? markdown)
    {
        var text = markdown ?? string.Empty;
        if (text.Length == 0)
        {
            return string.Empty;
        }

        var lines = text.Replace("\r\n", "\n").Split('\n');
        var output = new List<string>(lines.Length);

        foreach (var line in lines)
        {
            var trimmed = line.TrimEnd();

            // 分隔线 → 一行横线（视觉分隔保留）。
            if (trimmed.StartsWith("---", StringComparison.Ordinal) && trimmed.Trim('-').Length == 0)
            {
                output.Add("──────────");
                continue;
            }

            var body = trimmed;

            // 引用行：去行首符号（CHANGELOG 头部的说明就是引用块）。
            while (body.StartsWith("> ", StringComparison.Ordinal) || body == ">")
            {
                body = body == ">" ? string.Empty : body[2..];
            }

            // 标题：去 # 记号（保留文字与层级留白）。
            body = body.TrimStart();
            if (body.StartsWith("#", StringComparison.Ordinal))
            {
                body = body.TrimStart('#').TrimStart();
            }

            body = StripInline(body);
            output.Add(body);
        }

        return string.Join("\n", output);
    }

    /// <summary>去行内标记：链接、粗体、行内代码。</summary>
    private static string StripInline(string text)
    {
        var result = new System.Text.StringBuilder(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            // [文字](链接) → 文字
            if (text[i] == '[')
            {
                var labelEnd = text.IndexOf(']', i + 1);
                if (labelEnd > 0 && labelEnd + 1 < text.Length && text[labelEnd + 1] == '(')
                {
                    var linkEnd = text.IndexOf(')', labelEnd + 2);
                    if (linkEnd > labelEnd)
                    {
                        result.Append(text, i + 1, labelEnd - i - 1);
                        i = linkEnd + 1;
                        continue;
                    }
                }
            }

            // **粗体** / `代码` → 去掉成对标记
            if ((text[i] == '*' && i + 1 < text.Length && text[i + 1] == '*') || text[i] == '`')
            {
                var marker = text[i] == '*' ? "**" : "`";
                var close = text.IndexOf(marker, i + marker.Length, StringComparison.Ordinal);
                if (close > i)
                {
                    result.Append(text, i + marker.Length, close - i - marker.Length);
                    i = close + marker.Length;
                    continue;
                }
            }

            result.Append(text[i]);
            i++;
        }

        return result.ToString();
    }
}
