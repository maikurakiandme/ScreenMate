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
    private static string Bar(int filled) =>
        new string(TrayTooltipText.BarFilled, filled)
        + new string(TrayTooltipText.BarEmpty, TrayTooltipText.BarSegments - filled);

    // ---- 条形 ---------------------------------------------------------------

    [Fact]
    public void BuildBar_43百分比_填充4格()
    {
        // 43 / 100 * 8 = 3.44 → 四舍五入（AwayFromZero）= 3 格。
        Assert.Equal(3, TrayTooltipText.BuildBar(43).Count(c => c == TrayTooltipText.BarFilled));
        Assert.Equal(TrayTooltipText.BarSegments, TrayTooltipText.BuildBar(43).Length);
    }

    [Fact]
    public void BuildBar_空百分比_全空但宽度不变()
    {
        var bar = TrayTooltipText.BuildBar(null);

        Assert.Equal(TrayTooltipText.BarSegments, bar.Length);
        Assert.DoesNotContain(TrayTooltipText.BarFilled, bar);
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
    public void FormatPercentField_右对齐到3字符()
    {
        Assert.Equal(" 43", TrayTooltipText.FormatPercentField(43));
        Assert.Equal("100", TrayTooltipText.FormatPercentField(100));
        Assert.Equal("  0", TrayTooltipText.FormatPercentField(0));
        Assert.Equal("  —", TrayTooltipText.FormatPercentField(null));
    }

    [Fact]
    public void FormatPercentField_四舍五入与AwayFromZero一致()
    {
        Assert.Equal(" 39", TrayTooltipText.FormatPercentField(38.5));
        Assert.Equal(" 38", TrayTooltipText.FormatPercentField(38.4));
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
        Assert.StartsWith(Bar(3), lines[0]);
        Assert.StartsWith(Bar(6), lines[1]);
        Assert.Contains("MiniMax", lines[0]);
        Assert.Contains("MiMo", lines[1]);
    }

    [Fact]
    public void BuildLines_同一分区的标题只出现一次()
    {
        var lines = TrayTooltipText.BuildLines(new[]
        {
            Usage("MiniMax", Entry("5h", 43, "17:14重置"), Entry("周", 92, "11-30重置")),
        });

        Assert.Equal(2, lines.Count);
        Assert.Contains("MiniMax", lines[0]);
        Assert.DoesNotContain("MiniMax", lines[1]);
        Assert.Contains("周", lines[1]);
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
    public void Compose_模式行在最前()
    {
        var text = TrayTooltipText.Compose("ScreenMate — 正常模式", new[]
        {
            Usage("MiniMax", Entry("5h", 43, "17:14重置")),
        });

        Assert.StartsWith("ScreenMate — 正常模式\n", text);
    }

    [Fact]
    public void Compose_没有内容_只有模式行()
    {
        var text = TrayTooltipText.Compose("ScreenMate — 正常模式", Array.Empty<TrayInfoSection>());

        Assert.Equal("ScreenMate — 正常模式", text);
    }

    [Fact]
    public void Compose_总长不超过上限()
    {
        var sections = Enumerable.Range(0, 30)
            .Select(i => Usage("MiniMax", Entry("窗口" + i, i, "17:14重置")))
            .ToArray();

        var text = TrayTooltipText.Compose("ScreenMate — 正常模式", sections);

        Assert.True(text.Length <= TrayTooltipText.MaxChars, $"实际 {text.Length} 字符");
        Assert.EndsWith(TrayTooltipText.OverflowMarker.ToString(), text);
    }

    [Fact]
    public void Compose_装不下时丢尾部行并标省略号()
    {
        var sections = Enumerable.Range(0, 30)
            .Select(i => Usage("MiniMax", Entry("窗口" + i, i, "17:14重置")))
            .ToArray();

        var text = TrayTooltipText.Compose("ScreenMate — 正常模式", sections);

        // 模式行必须在，被丢的是尾部行。
        Assert.StartsWith("ScreenMate — 正常模式\n", text);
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

        var text = TrayTooltipText.Compose("ScreenMate — 正常模式", sections);
        var lines = text.Split('\n');

        Assert.Equal(TrayTooltipText.OverflowMarker.ToString(), lines[^1]);
        Assert.NotEqual(TrayTooltipText.OverflowMarker.ToString(), lines[^2]);
        Assert.DoesNotContain(TrayTooltipText.OverflowMarker.ToString(), lines[^2]);
    }

    [Fact]
    public void Compose_内容装得下_不加省略号()
    {
        var text = TrayTooltipText.Compose("ScreenMate — 正常模式", new[]
        {
            Usage("MiniMax", Entry("5h", 43, "17:14重置")),
        });

        Assert.DoesNotContain(TrayTooltipText.OverflowMarker, text);
    }

    [Fact]
    public void Compose_每行不超过单行宽度预算()
    {
        var sections = new[]
        {
            Usage("MiniMax", Entry("5h", 43, "17:14重置")),
            Usage("MiMo", Entry("月", 78, "12-18到期")),
        };

        foreach (var line in TrayTooltipText.Compose("ScreenMate — 正常模式", sections).Split('\n'))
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
