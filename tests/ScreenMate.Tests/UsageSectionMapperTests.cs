using ScreenMate.Core.Tray;
using ScreenMate.Core.Usage;

namespace ScreenMate.Tests;

/// <summary>
/// 用量 → 托盘提示分区的映射：分区结构、品牌色来源（theme）、低额度判定、摘要文案。
///
/// <para>对齐本身不在这里测：列宽/对齐由信息区窗口的 WPF Grid 保证
/// （列宽 = 该列所有单元格的最大宽度），这里只钉住「每格显示什么」。</para>
/// </summary>
public class UsageSectionMapperTests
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

    private static UsageProvider Mimo(double usedPercent, DateTimeOffset? expiresAt = null) =>
        new("mimo", "MiMo",
            new[] { new UsageWindow("月", usedPercent, 100 - usedPercent, expiresAt, IsExpiry: true) });

    private static Dictionary<string, TrayProviderTheme> Themes() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["minimax"] = new TrayProviderTheme("MiniMax", "#FF6452", "#9A0010"),
        ["mimo"] = new TrayProviderTheme("MiMo", "#FB8147"),
    };

    // ---- 分区结构 -------------------------------------------------------------

    [Fact]
    public void Build_每个provider一个分区_额度窗口是分区里的条目()
    {
        var providers = new[]
        {
            Minimax(
                new UsageWindow("5h", 38, 62, ResetToday),
                new UsageWindow("周", 17, 83, ResetNextMonth)),
            Mimo(58, ExpiryYearEnd),
        };

        var sections = UsageSectionMapper.Build(providers, Now);

        Assert.Equal(2, sections.Count);
        Assert.Equal("minimax", sections[0].SectionId);
        Assert.Equal(2, sections[0].Entries.Count);
        Assert.Equal("5h", sections[0].Entries[0].Label);
        Assert.Equal("周", sections[0].Entries[1].Label);
        Assert.Equal("mimo", sections[1].SectionId);
        Assert.Equal("月", sections[1].Entries[0].Label);
    }

    [Fact]
    public void Build_没有窗口名_占位破折号()
    {
        var providers = new[] { new UsageProvider("x", "X", new[] { new UsageWindow("", 10, 90) }) };

        Assert.Equal("—", UsageSectionMapper.Build(providers, Now).Single().Entries[0].Label);
    }

    [Fact]
    public void Build_品牌色来自theme_渐变与纯色都按声明来()
    {
        var providers = new[] { Minimax(new UsageWindow("5h", 10, 90)), Mimo(20) };

        var sections = UsageSectionMapper.Build(providers, Now, Themes());

        // MiniMax 声明了渐变终点 → 渐变；MiMo 没声明 → 纯色（副屏就是这样）。
        Assert.Equal("#FF6452", sections[0].Accent);
        Assert.Equal("#9A0010", sections[0].AccentTo);
        Assert.Equal("#FB8147", sections[1].Accent);
        Assert.Null(sections[1].AccentTo);
    }

    [Fact]
    public void Build_没有theme_不用品牌色()
    {
        var providers = new[] { Minimax(new UsageWindow("5h", 10, 90)) };

        var section = UsageSectionMapper.Build(providers, Now).Single();

        Assert.Null(section.Accent);
        Assert.Null(section.AccentTo);
    }

    [Fact]
    public void Build_theme里的名字覆盖默认名()
    {
        var providers = new[] { new UsageProvider("minimax", "旧名字", new[] { new UsageWindow("5h", 10, 90) }) };

        var section = UsageSectionMapper.Build(providers, Now, Themes()).Single();

        Assert.Equal("MiniMax", section.Title);
    }

    // ---- 百分比 ---------------------------------------------------------------

    [Theory]
    [InlineData(null, "—")]
    [InlineData(0d, "0%")]
    [InlineData(5d, "5%")]
    [InlineData(43d, "43%")]
    [InlineData(100d, "100%")]
    [InlineData(120d, "100%")]
    public void FormatPercent_整数百分比(double? used, string expected)
    {
        Assert.Equal(expected, TrayUsageFormatter.FormatPercent(used));
    }

    [Fact]
    public void FormatPercent_四舍五入到整数()
    {
        Assert.Equal("39%", TrayUsageFormatter.FormatPercent(38.5));
        Assert.Equal("38%", TrayUsageFormatter.FormatPercent(38.4));
    }

    // ---- 重置文案 -------------------------------------------------------------

    [Fact]
    public void FormatResetText_24小时内显示时刻_更远显示日期()
    {
        var tomorrowNoon = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.FromHours(8));

        Assert.Equal("12:34重置", TrayUsageFormatter.FormatResetText(
            new UsageWindow("5h", 50, 50, ResetToday), Now));

        Assert.Equal("11-30重置", TrayUsageFormatter.FormatResetText(
            new UsageWindow("周", 50, 50, tomorrowNoon), Now));
    }

    [Fact]
    public void FormatResetText_到期显示到期不显示重置()
    {
        Assert.Equal("12-31到期", TrayUsageFormatter.FormatResetText(
            new UsageWindow("月", 58, 42, ExpiryYearEnd, IsExpiry: true), Now));
    }

    [Fact]
    public void FormatResetText_没有重置时间_返回null()
    {
        Assert.Null(TrayUsageFormatter.FormatResetText(new UsageWindow("5h", 38, 62), Now));
    }

    // ---- 低额度 ---------------------------------------------------------------

    [Fact]
    public void IsLow_剩余不足10百分比_算低额度()
    {
        var providers = new[] { Minimax(new UsageWindow("5h", 92, 8, ResetToday)) };

        Assert.True(UsageSectionMapper.Build(providers, Now).Single().Entries[0].Low);
    }

    [Fact]
    public void IsLow_剩余恰好10百分比_也算低额度()
    {
        var providers = new[] { Minimax(new UsageWindow("5h", 90, 10)) };

        Assert.True(UsageSectionMapper.Build(providers, Now).Single().Entries[0].Low);
    }

    [Fact]
    public void IsLow_剩余充足_不算低额度()
    {
        var providers = new[] { Minimax(new UsageWindow("5h", 17, 83)) };

        Assert.False(UsageSectionMapper.Build(providers, Now).Single().Entries[0].Low);
    }

    // ---- 时间进度（2026-12-24：托盘条形的时间标记，按小时/天向上取整） -----------

    [Fact]
    public void ElapsedPercent_按小时向上取整_第几小时就是几分之几()
    {
        // 5h 窗口：重置 12:34 → 起点 07:34；Now 10:00 已过 2h26m → 已进入第 3 小时 → 3/5 = 60%。
        var window = new UsageWindow("5h", 60, 40, ResetToday, Duration: TimeSpan.FromHours(5));
        var start = ResetToday - TimeSpan.FromHours(5);

        Assert.Equal(60, UsageSectionMapper.ElapsedPercent(window, Now)!.Value, precision: 6);

        // 刚好在起点也算第 1 小时；起点后 5 分钟同样；刚好整 1 小时仍算第 1 小时，再过 1 秒才进第 2 小时。
        Assert.Equal(20, UsageSectionMapper.ElapsedPercent(window, start)!.Value, precision: 6);
        Assert.Equal(20, UsageSectionMapper.ElapsedPercent(window, start + TimeSpan.FromMinutes(5))!.Value, precision: 6);
        Assert.Equal(20, UsageSectionMapper.ElapsedPercent(window, start + TimeSpan.FromHours(1))!.Value, precision: 6);
        Assert.Equal(40, UsageSectionMapper.ElapsedPercent(window, start + TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1))!.Value, precision: 6);
    }

    [Fact]
    public void ElapsedPercent_超过24小时的窗口按天向上取整_第一天约7分之1()
    {
        // 周窗口：重置 12-01 00:00 → 起点 11-24 00:00。
        var window = new UsageWindow("周", 30, 70, ResetNextMonth, Duration: TimeSpan.FromDays(7));
        var start = ResetNextMonth - TimeSpan.FromDays(7);

        // 第 1 天（起点后 1 小时）→ 1/7 ≈ 14.29%。
        Assert.Equal(100.0 / 7, UsageSectionMapper.ElapsedPercent(window, start + TimeSpan.FromHours(1))!.Value, precision: 6);

        // Now = 11-29 10:00 → 已过 5d10h → 已进入第 6 天 → 6/7 ≈ 85.71%。
        Assert.Equal(600.0 / 7, UsageSectionMapper.ElapsedPercent(window, Now)!.Value, precision: 6);
    }

    [Fact]
    public void ElapsedPercent_不足1小时的窗口_仍用连续比例()
    {
        var window = new UsageWindow("30m", 10, 90, ResetToday, Duration: TimeSpan.FromMinutes(30));

        // 重置 12:34、周期 30m → 起点 12:04；Now 11:49 已过 -15min → 0（未到起点算 0）。
        Assert.Equal(0, UsageSectionMapper.ElapsedPercent(window, Now));

        var start = ResetToday - TimeSpan.FromMinutes(30);
        Assert.Equal(50, UsageSectionMapper.ElapsedPercent(window, start + TimeSpan.FromMinutes(15))!.Value, precision: 6);
    }

    [Fact]
    public void ElapsedPercent_非整档时长_档位边界按真实时间算()
    {
        // 90 分钟：2 个档（小时）；已过 45 分钟仍在第 1 档，第 1 档末 = 1h / 90min = 66.7%。
        var ninety = new UsageWindow("90m", 30, 70, ResetToday, Duration: TimeSpan.FromMinutes(90));
        var start90 = ResetToday - TimeSpan.FromMinutes(90);
        Assert.Equal(200.0 / 3, UsageSectionMapper.ElapsedPercent(ninety, start90 + TimeSpan.FromMinutes(45))!.Value, precision: 6);
        Assert.Equal(100, UsageSectionMapper.ElapsedPercent(ninety, start90 + TimeSpan.FromMinutes(75))!.Value, precision: 6);

        // 25 小时（>24h → 按天分档）：2 个档；第 1 档末 = 24h / 25h = 96%（不是一开始就 100%）。
        var twentyFive = new UsageWindow("25h", 10, 90, ResetToday, Duration: TimeSpan.FromHours(25));
        var start25 = ResetToday - TimeSpan.FromHours(25);
        Assert.Equal(96, UsageSectionMapper.ElapsedPercent(twentyFive, start25 + TimeSpan.FromHours(5))!.Value, precision: 6);
        Assert.Equal(100, UsageSectionMapper.ElapsedPercent(twentyFive, start25 + TimeSpan.FromHours(24.5))!.Value, precision: 6);
    }

    [Fact]
    public void ElapsedPercent_不知道周期时长_返回null不硬编造()
    {
        // 到期类的窗口（StepFun / 没给 start_at 的 MiMo）与余额类 → 没有时间进度。
        Assert.Null(UsageSectionMapper.ElapsedPercent(
            new UsageWindow("月", 58, 42, ExpiryYearEnd, IsExpiry: true), Now));
        Assert.Null(UsageSectionMapper.ElapsedPercent(
            new UsageWindow("5h", 38, 62, ResetToday), Now));
        Assert.Null(UsageSectionMapper.ElapsedPercent(
            new UsageWindow("5h", 38, 62, Duration: TimeSpan.FromHours(5)), Now));
    }

    [Fact]
    public void ElapsedPercent_越过重置点或未到起点_钳到0和100()
    {
        var beforeStart = new UsageWindow("5h", 0, 100, ResetToday, Duration: TimeSpan.FromHours(5));
        Assert.Equal(0, UsageSectionMapper.ElapsedPercent(beforeStart, ResetToday.AddDays(-1)));

        var pastReset = new UsageWindow("5h", 100, 0, ResetToday, Duration: TimeSpan.FromHours(5));
        Assert.Equal(100, UsageSectionMapper.ElapsedPercent(pastReset, ResetToday.AddHours(1)));
    }

    [Fact]
    public void Build_把时间进度传给条目()
    {
        var providers = new[]
        {
            Minimax(new UsageWindow("5h", 60, 40, ResetToday, Duration: TimeSpan.FromHours(5))),
            Mimo(58, ExpiryYearEnd),
        };

        var sections = UsageSectionMapper.Build(providers, Now);

        Assert.Equal(60, sections[0].Entries[0].ElapsedPercent!.Value, precision: 6);
        Assert.Null(sections[1].Entries[0].ElapsedPercent);
    }

    // ---- 有时间进度的行不再写重置文案（2026-12-24 用户要求） -------------------

    [Fact]
    public void Build_有时间进度标记的行_不再写重置文案()
    {
        var providers = new[] { Minimax(new UsageWindow("5h", 43, 57, ResetToday, Duration: TimeSpan.FromHours(5))) };

        var entry = UsageSectionMapper.Build(providers, Now).Single().Entries[0];

        Assert.NotNull(entry.ElapsedPercent);
        Assert.Equal("档60%", entry.Text); // 不写 "12:34重置"，改写当前档的预算百分比
    }

    [Fact]
    public void Build_有时间刻度但带附加文案_预算百分比在前保留附加文案()
    {
        var providers = new[]
        {
            Minimax(new UsageWindow("5h", 43, 57, ResetToday, Duration: TimeSpan.FromHours(5), Detail: "剩 100 Credits")),
        };

        var entry = UsageSectionMapper.Build(providers, Now).Single().Entries[0];

        Assert.Equal("档60% 剩 100 Credits", entry.Text);
    }

    [Fact]
    public void Build_没有时间进度的行_仍保留重置文案()
    {
        var noDuration = new[] { Minimax(new UsageWindow("5h", 43, 57, ResetToday)) };
        var expiry = new[] { Mimo(58, ExpiryYearEnd) };

        Assert.Equal("12:34重置", UsageSectionMapper.Build(noDuration, Now).Single().Entries[0].Text);
        Assert.Equal("12-31到期", UsageSectionMapper.Build(expiry, Now).Single().Entries[0].Text);
    }

    [Fact]
    public void 端到端_从MiniMax响应到托盘提示_条形带时间标记且不写重置文案不挂警告()
    {
        // ResetToday（12:34）作为 5h 窗口重置时刻；Now（10:00）→ 已过 2h26m → 第 3 小时 = 60%
        // → 12 格里标记落 round(0.6×12)=7；用量 100%（--% + 满格）→ 不挂 ⚠、不写重置文案。
        var body = $$"""
            {
              "base_resp": { "status_code": 0, "status_msg": "success" },
              "model_remains": [
                {
                  "model_name": "general",
                  "current_interval_remaining_percent": 0,
                  "end_time": {{ResetToday.ToUnixTimeMilliseconds()}},
                  "current_weekly_status": 3
                }
              ]
            }
            """;

        var provider = TokenUsageParser.ParseMinimax(body).Provider!;
        var sections = UsageSectionMapper.Build(new[] { provider }, Now);
        var line = TrayTooltipText.Compose(sections).Split('\n')[0];

        Assert.Equal("=======|===== --% MiniMax 5h 档60%", line);
    }

    // ---- 错误与旧数据标记 ------------------------------------------------------

    [Fact]
    public void Build_取数失败_错误挂在对应分区上()
    {
        var providers = new[] { Minimax(new UsageWindow("5h", 38, 62, ResetToday)) };
        var errors = new Dictionary<string, string> { ["minimax"] = "MiniMax：请求失败" };

        var section = UsageSectionMapper.Build(providers, Now, null, errors).Single();

        Assert.Equal("MiniMax：请求失败", section.Error);
    }

    [Fact]
    public void Build_旧数据标记挂在分区上()
    {
        var providers = new[] { Minimax(new UsageWindow("5h", 38, 62, ResetToday)) };

        var section = UsageSectionMapper.Build(providers, Now, null, null, "旧数据 12:34").Single();

        Assert.Equal("旧数据 12:34", section.Note);
    }

    // ---- 日志摘要与截断 -------------------------------------------------------

    [Fact]
    public void FormatSummary_一行摘要_厂商窗口百分比重置()
    {
        var providers = new[]
        {
            Minimax(new UsageWindow("5h", 38, 62, ResetToday)),
            Mimo(58, ExpiryYearEnd),
        };

        var summary = TrayUsageFormatter.FormatSummary(UsageSectionMapper.Build(providers, Now));

        Assert.Equal("MiniMax 5h 38% 12:34重置 | MiMo 月 58% 12-31到期", summary);
    }

    [Fact]
    public void Truncate_超过上限_截断()
    {
        // 托盘提示的截断兜底已迁到 TrayTooltipText（docs/design/29）：
        // 超长文本先在行内截到单行宽度预算 → 整段永远不超 127 字符上限。
        var text = TrayTooltipText.Compose(new[]
        {
            new TrayInfoSection("s", "s", "标题", new[]
            {
                new TrayInfoEntry("标签", 43, new string('x', 200)),
            }),
        });

        Assert.True(text.Length <= TrayTooltipText.MaxChars, $"实际 {text.Length} 字符");
        foreach (var line in text.Split('\n'))
        {
            Assert.True(
                TrayTooltipText.EstimateWidth(line) <= TrayTooltipText.MaxLineWidth,
                $"行宽 {TrayTooltipText.EstimateWidth(line)}：{line}");
        }
    }
}
