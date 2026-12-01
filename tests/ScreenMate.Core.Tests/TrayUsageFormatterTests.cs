using ScreenMate.Core.Usage;

namespace ScreenMate.Core.Tests;

/// <summary>
/// 托盘用量浮窗的排版逻辑：行模型（厂商/窗口/百分比/重置各占一列）、百分比格式、重置文案、低额度判定。
///
/// <para>对齐本身不在这里测：列宽/对齐由浮窗的 WPF Grid 保证（列宽 = 该列所有单元格的最大宽度），
/// 这里只钉住「每格显示什么」。</para>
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

    private static UsageProvider Mimo(double usedPercent, DateTimeOffset? expiresAt = null) =>
        new("mimo", "MiMo",
            new[] { new UsageWindow("月", usedPercent, 100 - usedPercent, expiresAt, IsExpiry: true) });

    // ---- 行模型 ---------------------------------------------------------------

    [Fact]
    public void BuildRows_每个额度窗口一行_厂商名与窗口名分列()
    {
        var providers = new[]
        {
            Minimax(
                new UsageWindow("5h", 38, 62, ResetToday),
                new UsageWindow("周", 17, 83, ResetNextMonth)),
            Mimo(58, ExpiryYearEnd),
        };

        var rows = TrayUsageFormatter.BuildRows(providers, Now);

        Assert.Equal(3, rows.Count);

        // 厂商名、窗口名各占一列（不再拼成一段文字）→ 浮窗里两列都能对齐。
        Assert.Equal("MiniMax", rows[0].ProviderName);
        Assert.Equal("5h", rows[0].WindowLabel);
        Assert.Equal("MiniMax", rows[1].ProviderName);
        Assert.Equal("周", rows[1].WindowLabel);
        Assert.Equal("MiMo", rows[2].ProviderName);
        Assert.Equal("月", rows[2].WindowLabel);
    }

    [Fact]
    public void BuildRows_带厂商主题色_供进度条上色()
    {
        var providers = new[]
        {
            new UsageProvider("minimax", "MiniMax", new[] { new UsageWindow("5h", 10, 90) }, BrandColor: "#FF6452"),
        };

        var row = TrayUsageFormatter.BuildRows(providers, Now).Single();

        Assert.Equal("#FF6452", row.BrandColor);
    }

    [Fact]
    public void BuildRows_没有窗口名_占位破折号()
    {
        var providers = new[] { new UsageProvider("x", "X", new[] { new UsageWindow("", 10, 90) }) };

        Assert.Equal("—", TrayUsageFormatter.BuildRows(providers, Now).Single().WindowLabel);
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

        Assert.True(TrayUsageFormatter.BuildRows(providers, Now).Single().IsLow);
    }

    [Fact]
    public void IsLow_剩余恰好10百分比_也算低额度()
    {
        var providers = new[] { Minimax(new UsageWindow("5h", 90, 10)) };

        Assert.True(TrayUsageFormatter.BuildRows(providers, Now).Single().IsLow);
    }

    [Fact]
    public void IsLow_剩余充足_不算低额度()
    {
        var providers = new[] { Minimax(new UsageWindow("5h", 17, 83)) };

        Assert.False(TrayUsageFormatter.BuildRows(providers, Now).Single().IsLow);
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

        var summary = TrayUsageFormatter.FormatSummary(TrayUsageFormatter.BuildRows(providers, Now));

        Assert.Equal("MiniMax 5h 38% 12:34重置 | MiMo 月 58% 12-31到期", summary);
    }

    [Fact]
    public void Truncate_超过上限_截断()
    {
        Assert.Equal(TrayUsageFormatter.MaxTooltipChars, TrayUsageFormatter.Truncate(new string('x', 200)).Length);
        Assert.Equal("abc", TrayUsageFormatter.Truncate("abc"));
    }
}
