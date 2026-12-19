using System.Text.Json;
using ScreenMate.Core.Usage;

namespace ScreenMate.Tests;

/// <summary>
/// token-usage 孪生解析器的**契约**测试（宿主侧一半，2026-12-04）。
///
/// <para><b>为什么需要</b>：副屏仪表盘由插件 JS 自己取数自己解析（<c>plugins/token-usage/index.js</c>），
/// 托盘提示由宿主取数后用 <see cref="TokenUsageParser"/> 解析 —— 两份实现必须给出同一套数字，
/// 而以前只有 C# 这边有测试。改了一边的字段口径，另一边会静默走偏，
/// 症状是「副屏显示 43%、托盘显示 50%」这种谁都不信的数据。</para>
///
/// <para><b>怎么保证两边一致</b>：fixture 与期望都在 <c>tests/fixtures/token-usage/</c>，
/// 另一半在 <c>tests/frontend/token-usage-contract.test.mjs</c>（node），
/// 两边读的是<b>同一份</b> <c>expectations.json</c>。</para>
/// </summary>
public class TokenUsageContractTests
{
    private static string FixtureDir
        => Path.Combine(AppContext.BaseDirectory, "fixtures", "token-usage");

    private sealed class ExpectedWindow
    {
        public string Label { get; set; } = string.Empty;

        public double UsedPercent { get; set; }

        public double RemainingPercent { get; set; }
    }

    private sealed class ContractCase
    {
        public string Name { get; set; } = string.Empty;

        public string Provider { get; set; } = string.Empty;

        public string Body { get; set; } = string.Empty;

        public bool Ok { get; set; }

        public bool Warn { get; set; }

        public string? ErrorContains { get; set; }

        public string? BalanceContains { get; set; }

        public List<ExpectedWindow> Windows { get; set; } = new();
    }

    private static List<ContractCase> LoadCases()
    {
        var json = File.ReadAllText(Path.Combine(FixtureDir, "expectations.json"));
        using var doc = JsonDocument.Parse(json);
        var cases = new List<ContractCase>();

        foreach (var element in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            var item = new ContractCase
            {
                Name = element.GetProperty("name").GetString()!,
                Provider = element.GetProperty("provider").GetString()!,
                Body = element.GetProperty("body").GetString()!,
                Ok = element.GetProperty("ok").GetBoolean(),
            };

            if (element.TryGetProperty("warn", out var warn))
            {
                item.Warn = warn.GetBoolean();
            }

            if (element.TryGetProperty("errorContains", out var error))
            {
                item.ErrorContains = error.GetString();
            }

            if (element.TryGetProperty("balanceContains", out var balance))
            {
                item.BalanceContains = balance.GetString();
            }

            if (element.TryGetProperty("windows", out var windows))
            {
                foreach (var w in windows.EnumerateArray())
                {
                    item.Windows.Add(new ExpectedWindow
                    {
                        Label = w.GetProperty("label").GetString()!,
                        UsedPercent = w.GetProperty("usedPercent").GetDouble(),
                        RemainingPercent = w.GetProperty("remainingPercent").GetDouble(),
                    });
                }
            }

            cases.Add(item);
        }

        return cases;
    }

    public static TheoryData<string> CaseNames()
    {
        var data = new TheoryData<string>();
        foreach (var c in LoadCases())
        {
            data.Add(c.Name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void HostParser_MatchesSharedContract(string name)
    {
        var testCase = LoadCases().Single(c => c.Name == name);
        var body = File.ReadAllText(Path.Combine(FixtureDir, testCase.Body));

        var result = testCase.Provider switch
        {
            "minimax" => TokenUsageParser.ParseMinimax(body),
            "mimo" => TokenUsageParser.ParseMimo(body),
            "glm" => TokenUsageParser.ParseGlm(body),
            "kimicode" => TokenUsageParser.ParseKimiCode(body),
            "stepfun" => TokenUsageParser.ParseStepfun(body),
            "deepseek" => TokenUsageParser.ParseDeepSeek(body),
            "kimi" => TokenUsageParser.ParseKimiBalance(body),
            _ => throw new InvalidOperationException("未知 provider：" + testCase.Provider),
        };

        if (!testCase.Ok)
        {
            Assert.False(result.Ok, $"{name}：期望解析失败，实际成功。");
            Assert.NotNull(result.Error);
            Assert.Contains(testCase.ErrorContains!, result.Error!, StringComparison.Ordinal);
            return;
        }

        Assert.True(result.Ok, $"{name}：期望解析成功，实际失败：{result.Error}");
        var provider = result.Provider!;
        Assert.Equal(testCase.Provider, provider.Id);

        // 余额类 provider（DeepSeek / Kimi 开放平台）在宿主侧仍产出一个「纯文本窗口」供托盘显示，
        // 但插件侧渲染成余额卡而不是额度窗口 —— 契约只核对文案里的金额。
        if (testCase.BalanceContains is not null)
        {
            Assert.Single(provider.Windows);
            Assert.Null(provider.Windows[0].UsedPercent);
            Assert.Contains(testCase.BalanceContains, provider.Windows[0].Detail ?? string.Empty, StringComparison.Ordinal);
            return;
        }

        Assert.Equal(testCase.Windows.Count, provider.Windows.Count);

        for (var i = 0; i < testCase.Windows.Count; i++)
        {
            var expected = testCase.Windows[i];
            var actual = provider.Windows[i];

            Assert.Equal(expected.Label, actual.Label);
            Assert.NotNull(actual.UsedPercent);
            Assert.NotNull(actual.RemainingPercent);
            Assert.Equal(expected.UsedPercent, actual.UsedPercent!.Value, precision: 2);
            Assert.Equal(expected.RemainingPercent, actual.RemainingPercent!.Value, precision: 2);
        }

        // 低额度告警的口径（剩余 ≤ 10%）两边共用同一个数：JS 侧断言 tu-warn 是否出现。
        if (testCase.Warn)
        {
            Assert.True(
                provider.Windows.Any(w => w.RemainingPercent is <= 10),
                $"{name}：期望至少一个窗口剩余 ≤ 10%（告警口径）。");
        }
    }

    /// <summary>fixture 必须真的被复制到输出目录（否则上面每个用例都会「找不到文件」而不是失败）。</summary>
    [Fact]
    public void FixturesAreCopiedToOutput()
    {
        Assert.True(File.Exists(Path.Combine(FixtureDir, "expectations.json")));
        Assert.True(File.Exists(Path.Combine(FixtureDir, "minimax-normal.json")));
    }
}
