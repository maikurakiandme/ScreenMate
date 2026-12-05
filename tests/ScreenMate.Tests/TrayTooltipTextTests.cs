using ScreenMate.Core.Tray;

namespace ScreenMate.Tests;

/// <summary>
/// 托盘提示的纯文本排版（docs/design/29）。
///
/// <para>这些用例钉住的是「纯文本方案能保证什么、不能保证什么」：
/// 条形列靠等宽字形钉住、百分比列靠右对齐钉住、总量与单行宽都有硬上限。</para>
/// </summary>
public class TrayTooltipTextTests
{
    private static TrayInfoSection Usage(
        string title = "MiniMax",
        params TrayInfoEntry[] entries) =>
        new("token-usage", "minimax", title, entries);

    private static TrayInfoEntry Entry(string label, double? percent, string? text = null, bool low = false) =>
        new(label, percent, text, low);

    /// <summary>按格数拼出条形（字形取自被测常量，避免测试里硬编码字符）。</summary>
    private static string Bar(int full, bool partial = false) =>
        new string(TrayTooltipText.BarFilled, full)
        + (partial ? TrayTooltipText.BarPartial.ToString() : string.Empty)
        + new string(TrayTooltipText.BarEmpty, TrayTooltipText.BarSegments - full - (partial ? 1 : 0));

    // ---- 条形 ---------------------------------------------------------------

    [Fact]
    public void BuildBar_43百分比_三格满加一格正在消耗()
    {
        // 43 / 100 * 8 = 3.44 → 3 格吃满 + 第 4 格正在被消耗。
        Assert.Equal(Bar(3, partial: true), TrayTooltipText.BuildBar(43));
        Assert.Equal(3, TrayTooltipText.BuildBar(43).Count(c => c == TrayTooltipText.BarFilled));
        Assert.Equal(TrayTooltipText.BarSegments, TrayTooltipText.BuildBar(43).Length);
    }

    [Fact]
    public void BuildBar_整数格的百分比_没有正在消耗的格子()
    {
        // 正好落在格边界（25% = 2 格 / 50% = 4 格 / 75% = 6 格）→ 不画「>」。
        Assert.Equal(Bar(2), TrayTooltipText.BuildBar(25));
        Assert.Equal(Bar(4), TrayTooltipText.BuildBar(50));
        Assert.Equal(Bar(6), TrayTooltipText.BuildBar(75));
        Assert.Equal(Bar(8), TrayTooltipText.BuildBar(100));
    }

    [Fact]
    public void BuildBar_正在消耗的格子前后分别是满格与空格()
    {
        for (var percent = 1; percent < 100; percent++)
        {
            var bar = TrayTooltipText.BuildBar(percent);
            var index = bar.IndexOf(TrayTooltipText.BarPartial);

            if (index < 0)
            {
                continue;
            }

            // 「>」前面全是吃满的格，后面全是没动的格。
            Assert.All(bar[..index], c => Assert.Equal(TrayTooltipText.BarFilled, c));
            Assert.All(bar[(index + 1)..], c => Assert.Equal(TrayTooltipText.BarEmpty, c));
        }
    }

    [Fact]
    public void BuildBar_用量越大_满格数不减()
    {
        var previous = 0;

        for (var percent = 0; percent <= 100; percent++)
        {
            var filled = TrayTooltipText.BuildBar(percent).Count(c => c == TrayTooltipText.BarFilled);

            Assert.True(filled >= previous, $"{percent}% 的满格数反而变少了");
            previous = filled;
        }
    }

    [Fact]
    public void BuildBar_空百分比_全空但宽度不变()
    {
        var bar = TrayTooltipText.BuildBar(null);

        Assert.Equal(TrayTooltipText.BarSegments, bar.Length);
        Assert.DoesNotContain(TrayTooltipText.BarFilled, bar);
        Assert.DoesNotContain(TrayTooltipText.BarPartial, bar);
    }

    [Fact]
    public void BuildBar_百分比不同_总长度恒定()
    {
        // 等宽字形 → 条形列的宽度必须恒定，否则列就歪了。
        foreach (var percent in new double?[] { null, 0, 1, 43, 92, 99, 100 })
        {
            Assert.Equal(TrayTooltipText.BarSegments, TrayTooltipText.BuildBar(percent).Length);
        }
    }

    [Fact]
    public void BuildBar_超出范围_钳到0和100()
    {
        Assert.Equal(0, TrayTooltipText.BuildBar(-5).Count(c => c == TrayTooltipText.BarFilled));
        Assert.Equal(TrayTooltipText.BarSegments, TrayTooltipText.BuildBar(150).Count(c => c == TrayTooltipText.BarFilled));
    }

    // ---- 百分比字段 ---------------------------------------------------------

    [Fact]
    public void FormatPercentField_两位补零_宽度恒定()
    {
        // 百分比单元格恒为「2 字符 + %」→ 整列宽度一致（2026-12-04 用户要求）。
        Assert.Equal("43%", TrayTooltipText.FormatPercentField(43));
        Assert.Equal("06%", TrayTooltipText.FormatPercentField(6));
        Assert.Equal("00%", TrayTooltipText.FormatPercentField(0));
        Assert.Equal("99%", TrayTooltipText.FormatPercentField(99));
        Assert.Equal("??%", TrayTooltipText.FormatPercentField(null));

        foreach (var percent in new double?[] { null, 0, 6, 43, 99, 100 })
        {
            Assert.Equal(3, TrayTooltipText.FormatPercentField(percent).Length);
        }
    }

    [Fact]
    public void FormatPercentField_用光写成双横线()
    {
        // 100%（额度用光）→ "--%"：占满两位数字的宽度，列不会歪。
        Assert.Equal("--%", TrayTooltipText.FormatPercentField(100));
        // 四舍五入到 100 也算用光（99.6% 与 100% 没有量级差别）。
        Assert.Equal("--%", TrayTooltipText.FormatPercentField(99.6));
        Assert.Equal("--%", TrayTooltipText.FormatPercentField(150));
    }

    [Fact]
    public void FormatPercentField_四舍五入与AwayFromZero一致()
    {
        Assert.Equal("39%", TrayTooltipText.FormatPercentField(38.5));
        Assert.Equal("38%", TrayTooltipText.FormatPercentField(38.4));
    }

    // ---- 行组装 -------------------------------------------------------------

    [Fact]
    public void BuildLines_条形在前标题在后_保证条形列对齐()
    {
        // 标题若放在条形前面，不同分区的标题长度会把条形列顶歪。
        var lines = TrayTooltipText.BuildLines(new[]
        {
            Usage("MiniMax", Entry("5h", 43, "17:14重置")),
            Usage("MiMo", Entry("月", 78, "12-18到期")),
        });

        Assert.Equal(2, lines.Count);
        Assert.StartsWith(Bar(3, partial: true), lines[0]);
        Assert.StartsWith(Bar(6, partial: true), lines[1]);
        Assert.Contains("MiniMax", lines[0]);
        Assert.Contains("MiMo", lines[1]);
    }

    [Fact]
    public void BuildLines_同一分区的每一行都写全厂商名()
    {
        // 一家厂商有两个额度窗口（MiniMax 的 5h + 周）时，两行都必须写全厂商名，
        // 否则第二行看不出归属谁（2026-12-04 用户反馈）。
        var lines = TrayTooltipText.BuildLines(new[]
        {
            Usage("MiniMax", Entry("5h", 43, "17:14重置"), Entry("周", 92, "11-30重置")),
        });

        Assert.Equal(2, lines.Count);
        Assert.Contains("MiniMax", lines[0]);
        Assert.Contains("MiniMax", lines[1]);
        Assert.Contains("周", lines[1]);
    }

    [Fact]
    public void BuildLines_厂商名在百分比之后_条形列仍然对齐()
    {
        var lines = TrayTooltipText.BuildLines(new[]
        {
            Usage("MiniMax", Entry("5h", 43, "17:14重置"), Entry("周", 92, "11-30重置")),
            Usage("MiMo", Entry("月", 78, "12-18到期")),
        });

        // 每行都是「条形 + 空格 + 百分比 + 空格 + 厂商名 …」→ 条形列、百分比列对齐。
        Assert.StartsWith(Bar(3, partial: true), lines[0]);
        Assert.StartsWith(Bar(7, partial: true), lines[1]);
        Assert.StartsWith(Bar(6, partial: true), lines[2]);

        Assert.Contains("43% MiniMax", lines[0]);
        Assert.Contains("92% MiniMax", lines[1]);
        Assert.Contains("78% MiMo", lines[2]);
    }

    [Fact]
    public void BuildLines_厂商名补空格_标签列对齐()
    {
        // 2026-12-05 用户要求：厂商名短的补空格到最长的那个长度 → 后面的标签列对齐。
        var lines = TrayTooltipText.BuildLines(new[]
        {
            Usage("MiniMax", Entry("5h", 43, "17:14重置")),
            Usage("MiMo", Entry("月", 78, "12-18到期")),
        });

        // 「MiniMax」是 7 个半角单位 → 「MiMo」补 3 个空格。
        Assert.Contains("MiMo   ", lines[1]);

        // 标签列起点相同 → 标签对齐。
        Assert.Equal(
            lines[0].IndexOf("5h", StringComparison.Ordinal),
            lines[1].IndexOf("月", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildLines_没有厂商名_占住标题列不挤后面的标签()
    {
        var lines = TrayTooltipText.BuildLines(new[]
        {
            Usage("MiniMax", Entry("5h", 43, "17:14重置")),
            Usage(string.Empty, Entry("月", 78, "12-18到期")),
        });

        // 标题列宽 = 「MiniMax」→ 没有标题的行也占住这 7 个单位 → 标签列仍然对齐。
        Assert.Equal(
            lines[0].IndexOf("5h", StringComparison.Ordinal),
            lines[1].IndexOf("月", StringComparison.Ordinal));
    }

    [Fact]
    public void MeasureTitleColumn_取最宽的厂商名()
    {
        var width = TrayTooltipText.MeasureTitleColumn(new[]
        {
            Usage("MiniMax", Entry("5h", 43)),
            Usage("MiMo", Entry("月", 78)),
            Usage("天气", Entry("北京", null)),
        });

        // 「MiniMax」= 7 个半角单位；「天气」= 4（中文算 2）。
        Assert.Equal(7, width);
    }

    [Fact]
    public void PadToWidth_补空格到目标宽度()
    {
        Assert.Equal("MiMo   ", TrayTooltipText.PadToWidth("MiMo", 7));
        Assert.Equal("MiniMax", TrayTooltipText.PadToWidth("MiniMax", 7));
        // 中文按 2 个半角单位算 → 「天气」(4) 补到 6 需要 2 个空格。
        Assert.Equal("天气  ", TrayTooltipText.PadToWidth("天气", 6));
    }

    [Fact]
    public void BuildLines_纯文本条目_没有条形也没有百分比()
    {
        var lines = TrayTooltipText.BuildLines(new[]
        {
            new TrayInfoSection("weather", "w", "天气", new[] { Entry("北京", null, "26° 多云") }),
        });

        Assert.Single(lines);
        Assert.DoesNotContain(TrayTooltipText.BarFilled, lines[0]);
        Assert.Contains("天气", lines[0]);
        Assert.Contains("北京", lines[0]);
        Assert.Contains("26° 多云", lines[0]);
    }

    [Fact]
    public void BuildLines_低额度_行尾加警示标记()
    {
        var lines = TrayTooltipText.BuildLines(new[]
        {
            Usage("MiniMax", Entry("周", 92, "11-30重置", low: true)),
        });

        Assert.EndsWith(TrayTooltipText.LowMarker.ToString(), lines[0]);
    }

    [Fact]
    public void BuildLines_分区错误_单独一行且不带条形()
    {
        var lines = TrayTooltipText.BuildLines(new[]
        {
            new TrayInfoSection("token-usage", "minimax", "MiniMax", Array.Empty<TrayInfoEntry>(), Error: "MiniMax：请求失败"),
        });

        Assert.Single(lines);
        Assert.Contains("请求失败", lines[0]);
        Assert.DoesNotContain(TrayTooltipText.BarFilled, lines[0]);
    }

    [Fact]
    public void BuildLines_备注去重_多个分区同一句只出一行()
    {
        var lines = TrayTooltipText.BuildLines(new[]
        {
            new TrayInfoSection("token-usage", "a", "MiniMax", new[] { Entry("5h", 43) }, Note: "旧数据 12:34"),
            new TrayInfoSection("token-usage", "b", "MiMo", new[] { Entry("月", 78) }, Note: "旧数据 12:34"),
        });

        Assert.Equal(3, lines.Count);
        Assert.Equal("旧数据 12:34", lines[2]);
    }

    // ---- 拼装（预算） -------------------------------------------------------

    [Fact]
    public void Compose_没有模式行_第一行就是内容()
    {
        // 2026-12-04 用户决定：删掉「ScreenMate — 接管模式已启用」那一行
        // （托盘图标本身就分接管 / 空闲两套图，模式一眼可辨）→ 提示里全是内容。
        var text = TrayTooltipText.Compose(new[]
        {
            Usage("MiniMax", Entry("5h", 43, "17:14重置")),
        });

        Assert.StartsWith(Bar(3, partial: true), text);
        Assert.DoesNotContain("ScreenMate", text);
        Assert.DoesNotContain("接管模式", text);
    }

    [Fact]
    public void Compose_没有内容_返回空字符串()
    {
        // 空提示 = 悬停什么都不显示 → 占位文案由调用方（App 层）决定。
        Assert.Equal(string.Empty, TrayTooltipText.Compose(Array.Empty<TrayInfoSection>()));
    }

    [Fact]
    public void Compose_总长不超过上限()
    {
        var sections = Enumerable.Range(0, 30)
            .Select(i => Usage("MiniMax", Entry("窗口" + i, i, "17:14重置")))
            .ToArray();

        var text = TrayTooltipText.Compose(sections);

        Assert.True(text.Length <= TrayTooltipText.MaxChars, $"实际 {text.Length} 字符");
        Assert.EndsWith(TrayTooltipText.OverflowMarker.ToString(), text);
    }

    [Fact]
    public void Compose_装不下时丢尾部行并标省略号()
    {
        var sections = Enumerable.Range(0, 30)
            .Select(i => Usage("MiniMax", Entry("窗口" + i, i, "17:14重置")))
            .ToArray();

        var text = TrayTooltipText.Compose(sections);

        // 被丢的是尾部行，前面的行都在。
        Assert.Contains("窗口0", text);
        Assert.DoesNotContain("窗口29", text);
    }

    [Fact]
    public void Compose_省略号单独占一行_不挂在行尾()
    {
        // 挂在行尾会被读成「最后一行被截断」，实际含义是「后面还有行被丢掉」——
        // 两者对用户含义不同（真机验出：插件第 2 个条目被挤掉，显示成「现在 12:11:19…」）。
        var sections = Enumerable.Range(0, 30)
            .Select(i => Usage("MiniMax", Entry("窗口" + i, i, "17:14重置")))
            .ToArray();

        var text = TrayTooltipText.Compose(sections);
        var lines = text.Split('\n');

        Assert.Equal(TrayTooltipText.OverflowMarker.ToString(), lines[^1]);
        Assert.NotEqual(TrayTooltipText.OverflowMarker.ToString(), lines[^2]);
        Assert.DoesNotContain(TrayTooltipText.OverflowMarker.ToString(), lines[^2]);
    }

    [Fact]
    public void Compose_补齐会把内容挤掉_退回不补齐保内容()
    {
        // 厂商名补空格会吃字符预算 → 可能把整行内容挤掉。
        // 内容优先于对齐：补齐版丢行时自动退回自然流。
        var sections = new List<TrayInfoSection>
        {
            Usage("SomeVeryLongVendorName", Entry("5h", 40, "14:18重置")),
        };

        for (var i = 0; i < 6; i++)
        {
            sections.Add(Usage("MiniMax", Entry("窗口" + i, 40, "14:18重置")));
        }

        var text = TrayTooltipText.Compose(sections);
        var contentLines = text.Split('\n').Where(line => line != TrayTooltipText.OverflowMarker.ToString()).ToArray();

        // 自然流能留下 3 行，补齐版只能留下 2 行 → 选自然流。
        Assert.Equal(3, contentLines.Length);
        Assert.EndsWith(TrayTooltipText.OverflowMarker.ToString(), text);

        // 没有补空格（厂商名后只有一个分隔空格）。
        Assert.DoesNotContain("MiniMax" + new string(' ', 5), text);
    }

    [Fact]
    public void Compose_内容装得下_不加省略号()
    {
        var text = TrayTooltipText.Compose(new[]
        {
            Usage("MiniMax", Entry("5h", 43, "17:14重置")),
        });

        Assert.DoesNotContain(TrayTooltipText.OverflowMarker, text);
    }

    [Fact]
    public void Compose_两家厂商三个窗口加一行插件内容_仍装得下()
    {
        // 删掉模式行省出 19~24 字符 → 厂商名每行重复后，
        // 「两家厂商三个窗口 + 一行插件内容」这种满载场景也能装进 127 字符。
        var text = TrayTooltipText.Compose(new[]
        {
            Usage("MiniMax", Entry("5h", 40, "14:18重置"), Entry("周", 29, "12-08重置")),
            Usage("MiMo", Entry("月", 44, "12-18到期")),
            new TrayInfoSection("tray-demo", "clock", "本机时间", new[] { Entry("现在", null, "17:32:46") }),
        });

        Assert.True(text.Length <= TrayTooltipText.MaxChars, $"实际 {text.Length} 字符");
        Assert.DoesNotContain(TrayTooltipText.OverflowMarker, text);
        Assert.Contains("本机时间", text);
    }

    [Fact]
    public void Compose_每行不超过单行宽度预算()
    {
        var sections = new[]
        {
            Usage("MiniMax", Entry("5h", 43, "17:14重置")),
            Usage("MiMo", Entry("月", 78, "12-18到期")),
        };

        foreach (var line in TrayTooltipText.Compose(sections).Split('\n'))
        {
            Assert.True(
                TrayTooltipText.EstimateWidth(line) <= TrayTooltipText.MaxLineWidth,
                $"行宽 {TrayTooltipText.EstimateWidth(line)} > {TrayTooltipText.MaxLineWidth}：{line}");
        }
    }

    [Fact]
    public void Compose_超长文本_被截断而不是撑破行宽()
    {
        var longText = new string('x', 200);
        var lines = TrayTooltipText.BuildLines(new[]
        {
            new TrayInfoSection("p", "s", "标题", new[] { Entry("标签", null, longText) }),
        });

        Assert.True(TrayTooltipText.EstimateWidth(lines[0]) <= TrayTooltipText.MaxLineWidth);
        Assert.EndsWith(TrayTooltipText.OverflowMarker.ToString(), lines[0]);
    }

    // ---- 宽度估算 -----------------------------------------------------------

    [Fact]
    public void EstimateWidth_中文算两个半角()
    {
        Assert.Equal(3, TrayTooltipText.EstimateWidth("abc"));
        Assert.Equal(4, TrayTooltipText.EstimateWidth("中文"));
        Assert.Equal(4, TrayTooltipText.EstimateWidth("a中b"));
    }

    [Fact]
    public void TruncateLine_不宽的行原样返回()
    {
        Assert.Equal("短行", TrayTooltipText.TruncateLine("短行"));
    }

    [Fact]
    public void TruncateLine_宽行截断且不切半CJK()
    {
        var line = new string('中', 60);
        var truncated = TrayTooltipText.TruncateLine(line);

        Assert.True(TrayTooltipText.EstimateWidth(truncated) <= TrayTooltipText.MaxLineWidth);
        // 结尾是省略号，且前面没有半个字符（UTF-16 代理对不适用，中文是单 code unit）。
        Assert.EndsWith(TrayTooltipText.OverflowMarker.ToString(), truncated);
    }
}
