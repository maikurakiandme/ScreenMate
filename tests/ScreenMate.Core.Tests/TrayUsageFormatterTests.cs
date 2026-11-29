using ScreenMate.Core.Usage;

namespace ScreenMate.Core.Tests;

/// <summary>
/// 托盘提示的用量排版：用量条、Credits 短格式、图表式行格式（用量 + 重置时间）、127 字符上限。
/// </summary>
public class TrayUsageFormatterTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 11, 29, 10, 0, 0, TimeSpan.FromHours(8));

    /// <summary>今天 12:34 重置（24 小时内 → 显示时刻）。</summary>
    private static readonly DateTimeOffset ResetToday =
        new(2026, 11, 29, 12, 34, 0, TimeSpan.FromHours(8));

    /// <summary>12-01 重置（24 小时外 → 显示日期）。</summary>
    private static readonly DateTimeOffset ResetNextMonth =
        new(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(8));

    /// <summary>MiMo 周期 12-31 到期。</summary>
    private static readonly DateTimeOffset ExpiryYearEnd =
        new(2026, 12, 31, 0, 0, 0, TimeSpan.FromHours(8));

    private static UsageProvider Minimax(params UsageWindow[] windows) =>
        new("minimax", "MiniMax", windows);

    private static UsageProvider Mimo(double usedPercent, double? credits = null, DateTimeOffset? expiresAt = null) =>
        new("mimo", "MiMo",
            new[] { new UsageWindow("月", usedPercent, 100 - usedPercent, expiresAt, IsExpiry: true) },
            credits);

    // ---- 用量条 ---------------------------------------------------------------

    [Theory]
    [InlineData(null, "□□□□□□□□")]
    [InlineData(0d, "□□□□□□□□")]
    [InlineData(5d, "□□□□□□□□")]
    [InlineData(7d, "■□□□□□□□")]
    [InlineData(38d, "■■■□□□□□")]
    [InlineData(50d, "■■■■□□□□")]
    [InlineData(100d, "■■■■■■■■")]
    [InlineData(120d, "■■■■■■■■")]
    public void BuildBar_按已用百分比填充8格(double? used, string expected)
    {
        Assert.Equal(expected, TrayUsageFormatter.BuildBar(used));
    }

    // ---- Credits 短格式（与插件 JS 的 formatCredits 同规则）---------------------

    [Theory]
    [InlineData(9999d, "9999")]
    [InlineData(12300d, "12.3K")]
    [InlineData(580000d, "580K")]
    [InlineData(580000000d, "580M")]
    [InlineData(1800000000d, "1.8B")]
    [InlineData(34000000000d, "34B")]
    public void FormatCredits_大整数用B_M_K短格式(double value, string expected)
    {
        Assert.Equal(expected, TrayUsageFormatter.FormatCredits(value));
    }

    // ---- 行格式（条形 + 用量 + 窗口 + 重置时间）--------------------------------

    [Fact]
    public void FormatBlock_每窗口一行_用量与重置时间同排()
    {
        var providers = new[]
        {
            Minimax(
                new UsageWindow("5h", 38, 62, ResetToday),
                new UsageWindow("周", 17, 83, ResetNextMonth)),
            Mimo(58, 580000000, ExpiryYearEnd),
        };

        var block = TrayUsageFormatter.FormatBlock(providers, Now);

        Assert.Equal(
            "■■■□□□□□  38% MiniMax 5h 12:34重置\n"
            + "■□□□□□□□  17% MiniMax 周 12-01重置\n"
            + "■■■■■□□□  58% MiMo 月 剩 580M 12-31到期",
            block);
    }

    [Fact]
    public void FormatBlock_24小时内重置显示时刻_更远显示日期()
    {
        var tomorrowNoon = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.FromHours(8));
        var providers = new[]
        {
            Minimax(
                new UsageWindow("5h", 50, 50, ResetToday),
                new UsageWindow("周", 50, 50, tomorrowNoon)),
        };

        var block = TrayUsageFormatter.FormatBlock(providers, Now);

        Assert.Contains("12:34重置", block);
        Assert.Contains("11-30重置", block);
    }

    [Fact]
    public void FormatBlock_到期时间显示到期不显示重置()
    {
        var providers = new[] { Mimo(58, null, ExpiryYearEnd) };

        var block = TrayUsageFormatter.FormatBlock(providers, Now);

        Assert.Contains("12-31到期", block);
        Assert.DoesNotContain("重置", block);
    }

    [Fact]
    public void FormatBlock_窗口名始终显示_方便区分多窗口()
    {
        // 窗口名（5h / 周 / 月）始终显示：MiniMax 只剩一个窗口时它仍指明是哪个窗口。
        var providers = new[] { Mimo(58, 580000000, ExpiryYearEnd) };

        var block = TrayUsageFormatter.FormatBlock(providers, Now);

        Assert.StartsWith("■■■■■□□□  58% MiMo 月 剩 580M", block);
    }

    [Fact]
    public void FormatBlock_没有重置时间_不带尾巴()
    {
        var providers = new[] { Minimax(new UsageWindow("5h", 38, 62)) };

        var block = TrayUsageFormatter.FormatBlock(providers, Now);

        Assert.Equal("■■■□□□□□  38% MiniMax 5h", block);
    }

    [Fact]
    public void FormatBlock_剩余不足10百分号_行尾加预警标记()
    {
        var providers = new[]
        {
            Minimax(
                new UsageWindow("5h", 92, 8, ResetToday),
                new UsageWindow("周", 17, 83, ResetNextMonth)),
        };

        var block = TrayUsageFormatter.FormatBlock(providers, Now);
        var rows = block.Split('\n');

        Assert.EndsWith("12:34重置 ⚠", rows[0]);
        Assert.DoesNotContain("⚠", rows[1]);
    }

    [Fact]
    public void FormatBlock_剩余恰好10百分号_也预警()
    {
        var providers = new[] { Minimax(new UsageWindow("5h", 90, 10)) };

        Assert.Contains("⚠", TrayUsageFormatter.FormatBlock(providers, Now));
    }

    [Fact]
    public void FormatBlock_百分比右对齐三位_100的行标签列不偏移()
    {
        var providers = new[]
        {
            Minimax(
                new UsageWindow("5h", 100, 0),
                new UsageWindow("周", 8, 92)),
        };

        var rows = TrayUsageFormatter.FormatBlock(providers, Now).Split('\n');

        Assert.StartsWith("■■■■■■■■ 100% MiniMax", rows[0]);
        Assert.StartsWith("■□□□□□□□   8% MiniMax", rows[1]);
    }

    [Fact]
    public void FormatBlock_错误行追加在后面()
    {
        var providers = new[] { Mimo(58) };
        var errors = new[] { "MiniMax：Key 无效或与所选区域不匹配" };

        var block = TrayUsageFormatter.FormatBlock(providers, Now, errors);

        Assert.EndsWith("\nMiniMax：Key 无效或与所选区域不匹配", block);
    }

    [Fact]
    public void FormatBlock_只有错误_就是错误行()
    {
        var block = TrayUsageFormatter.FormatBlock(
            Array.Empty<UsageProvider>(),
            Now,
            new[] { "MiniMax：请求失败（HTTP 0）" });

        Assert.Equal("MiniMax：请求失败（HTTP 0）", block);
    }

    [Fact]
    public void FormatBlock_百分比四舍五入到整数()
    {
        var providers = new[] { Minimax(new UsageWindow("5h", 38.5, 61.5)) };

        Assert.Contains("39%", TrayUsageFormatter.FormatBlock(providers, Now));
    }

    // ---- 组装与 127 上限 ------------------------------------------------------

    [Fact]
    public void Compose_模式行加用量块_换行拼接()
    {
        var text = TrayUsageFormatter.Compose("ScreenMate — 正常模式", "■■□□□□□□  18% MiMo 月 12-31到期");

        Assert.Equal("ScreenMate — 正常模式\n■■□□□□□□  18% MiMo 月 12-31到期", text);
    }

    [Fact]
    public void Compose_没有用量块_只有模式行()
    {
        Assert.Equal("ScreenMate — 正常模式", TrayUsageFormatter.Compose("ScreenMate — 正常模式", null));
        Assert.Equal("ScreenMate — 正常模式", TrayUsageFormatter.Compose("ScreenMate — 正常模式", "  "));
    }

    [Fact]
    public void Compose_旧数据标记_放得下用完整版()
    {
        var text = TrayUsageFormatter.Compose(
            "ScreenMate — 正常模式",
            "■■■□□□□□  38% MiniMax 5h 12:34重置",
            TrayUsageFormatter.FormatStaleNote(ResetToday));

        Assert.EndsWith("\n旧数据 12:34", text);
    }

    [Fact]
    public void Compose_旧数据标记_放不下退化成旧数据()
    {
        // 完整版「旧数据 12:34」超预算 → 退化成「旧数据」，正文一个字都不能动。
        var text = TrayUsageFormatter.Compose(
            new string('M', 17),
            new string('x', 101),
            TrayUsageFormatter.FormatStaleNote(ResetToday));

        Assert.EndsWith("\n旧数据", text);
        Assert.DoesNotContain("12:34", text);
    }

    [Fact]
    public void Compose_旧数据标记_连旧数据都放不下_就不加()
    {
        var text = TrayUsageFormatter.Compose(new string('M', 17), new string('x', 109), "旧数据 12:34");

        Assert.Equal(127, text.Length);
        Assert.DoesNotContain("旧数据", text);
    }

    [Fact]
    public void Compose_超过127字符_截断到上限()
    {
        var text = TrayUsageFormatter.Compose(new string('M', 200), new string('x', 200));

        Assert.Equal(TrayUsageFormatter.MaxTooltipChars, text.Length);
        Assert.EndsWith("…", text);
    }

    [Fact]
    public void Compose_最坏组合_不超上限()
    {
        // 最坏情况：两家全窗口预警 + 旧数据标记。
        var providers = new[]
        {
            Minimax(
                new UsageWindow("5h", 92, 8, ResetToday),
                new UsageWindow("周", 92, 8, ResetNextMonth)),
            Mimo(92, 580000000, ExpiryYearEnd),
        };
        var block = TrayUsageFormatter.FormatBlock(providers, Now);

        var text = TrayUsageFormatter.Compose(
            "ScreenMate — 接管模式已启用",
            block,
            TrayUsageFormatter.FormatStaleNote(ResetToday));

        Assert.True(
            text.Length <= TrayUsageFormatter.MaxTooltipChars,
            $"最坏组合 {text.Length} 字符超上限：{text}");
    }
}
