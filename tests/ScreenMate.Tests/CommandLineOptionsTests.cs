using ScreenMate.Core.Startup;

namespace ScreenMate.Tests;

/// <summary>命令行参数解析（docs/design/15 §P2-1：解析逻辑抽成纯函数后必须可测）。</summary>
public class CommandLineOptionsTests
{
    [Fact]
    public void Parse_NullOrEmpty_ReturnsDefaults()
    {
        var options = CommandLineOptions.Parse(null);

        Assert.False(options.UpdateNow);
        Assert.False(options.Takeover);
        Assert.False(options.OpenSettings);
        Assert.False(options.Silent);
        Assert.False(options.DevSimulation);
        Assert.False(options.UsagePreview);
        Assert.Equal(1, options.DevSimulationCount);
        Assert.Null(options.Scene);
        Assert.Null(options.UpdateSource);
    }

    [Fact]
    public void Parse_ReadsAllFlags()
    {
        var options = CommandLineOptions.Parse(new[]
        {
            "--takeover",
            "--settings",
            "--silent",
            "--dev-preview",
            "--usage-preview",
            "--edit-layout",
        });

        Assert.True(options.Takeover);
        Assert.True(options.OpenSettings);
        Assert.True(options.Silent);
        Assert.True(options.DevPreview);
        Assert.True(options.UsagePreview);
        Assert.True(options.EditLayout);
    }

    [Fact]
    public void Parse_IsCaseInsensitive()
    {
        var options = CommandLineOptions.Parse(new[] { "--TAKEOVER", "--Scene", "工作" });

        Assert.True(options.Takeover);
        Assert.Equal("工作", options.Scene);
    }

    [Fact]
    public void Parse_DevSim_WithoutCount_DefaultsToOne()
    {
        var options = CommandLineOptions.Parse(new[] { "--dev-sim" });

        Assert.True(options.DevSimulation);
        Assert.Equal(1, options.DevSimulationCount);
    }

    [Fact]
    public void Parse_DevSim_WithCount_ConsumesNumber()
    {
        var options = CommandLineOptions.Parse(new[] { "--dev-sim", "3", "--takeover" });

        Assert.True(options.DevSimulation);
        Assert.Equal(3, options.DevSimulationCount);
        Assert.True(options.Takeover);
    }

    [Fact]
    public void Parse_DevSim_WithNonNumber_DoesNotConsumeNextArg()
    {
        var options = CommandLineOptions.Parse(new[] { "--dev-sim", "--takeover" });

        Assert.True(options.DevSimulation);
        Assert.Equal(1, options.DevSimulationCount);
        Assert.True(options.Takeover);
    }

    [Fact]
    public void Parse_UpdateSource_TakesValue()
    {
        var options = CommandLineOptions.Parse(new[] { "--update-source", @"D:\dist\vp" });

        Assert.Equal(@"D:\dist\vp", options.UpdateSource);
    }

    [Fact]
    public void Parse_UpdateSource_WithoutValue_IsNull()
    {
        var options = CommandLineOptions.Parse(new[] { "--update-source" });

        Assert.Null(options.UpdateSource);
    }

    [Fact]
    public void Parse_MarketSource_TakesValue()
    {
        var options = CommandLineOptions.Parse(new[] { "--market-source", @"D:\fake-market" });

        Assert.Equal(@"D:\fake-market", options.MarketSource);
    }

    [Fact]
    public void Parse_MarketSource_WithoutValue_IsNull()
    {
        var options = CommandLineOptions.Parse(new[] { "--market-source" });

        Assert.Null(options.MarketSource);
    }

    [Fact]
    public void Parse_UnknownArguments_AreIgnored()
    {
        var options = CommandLineOptions.Parse(new[] { "--nope", "value", "--takeover" });

        Assert.True(options.Takeover);
    }

    [Fact]
    public void Parse_DiagnosticsFlag_EnablesDiagnostics()
    {
        var options = CommandLineOptions.Parse(new[] { "--diagnostics" });

        Assert.True(options.Diagnostics);
    }

    [Fact]
    public void Parse_Diagnostics_OffByDefault()
    {
        // 环境变量没设时默认关闭（诊断能力不进用户默认路径）。
        if (CommandLineOptions.IsDiagnosticsEnabled())
        {
            return;
        }

        var options = CommandLineOptions.Parse(new[] { "--takeover" });

        Assert.False(options.Diagnostics);
    }

    [Fact]
    public void Parse_DevSimSide_Valid()
    {
        var options = CommandLineOptions.Parse(new[] { "--dev-sim", "--dev-sim-side", "topleft" });

        Assert.Equal("topleft", options.DevSimulationSide);
    }

    [Fact]
    public void Parse_DevSimSide_Unknown_FallsBackToRight()
    {
        var options = CommandLineOptions.Parse(new[] { "--dev-sim", "--dev-sim-side", "diagonal" });

        Assert.Equal("right", options.DevSimulationSide);
    }
}
