using ScreenMate.Core.Usage;

namespace ScreenMate.Tests;

/// <summary>
/// Token 额度响应解析（托盘用量提示的孪生实现，契约见 docs/design/12）。
/// 这里的用例把插件 JS 踩过的坑全部钉住：general 过滤、usage_count 是「剩余」、
/// 周状态 3 = 无周限额、HTTP 200 + base_resp 业务错误（1004 = 假 Key）。
/// </summary>
public class TokenUsageParserTests
{
    // ---- MiniMax --------------------------------------------------------------

    [Fact]
    public void ParseMinimax_标准响应_解析5h与周窗口()
    {
        var body = """
        {
          "model_remains": [
            { "model_name": "general", "current_interval_remaining_percent": 62, "end_time": 1764320000000,
              "current_weekly_remaining_percent": 83, "current_weekly_status": 1, "weekly_end_time": 1764900000000 }
          ],
          "base_resp": { "status_code": 0, "status_msg": "success" }
        }
        """;

        var result = TokenUsageParser.ParseMinimax(body);

        Assert.True(result.Ok);
        Assert.Equal("minimax", result.Provider!.Id);
        Assert.Equal("MiniMax", result.Provider.Name);
        Assert.Equal(2, result.Provider.Windows.Count);
        Assert.Equal("5h", result.Provider.Windows[0].Label);
        Assert.Equal(38, result.Provider.Windows[0].UsedPercent);
        Assert.Equal(62, result.Provider.Windows[0].RemainingPercent);
        Assert.Equal("周", result.Provider.Windows[1].Label);
        Assert.Equal(17, result.Provider.Windows[1].UsedPercent);

        // 重置时间 = end_time / weekly_end_time（毫秒时间戳 → 本地时间）。
        Assert.Equal(
            DateTimeOffset.FromUnixTimeMilliseconds(1764320000000).UtcDateTime,
            result.Provider.Windows[0].ResetsAt!.Value.UtcDateTime);
        Assert.Equal(
            DateTimeOffset.FromUnixTimeMilliseconds(1764900000000).UtcDateTime,
            result.Provider.Windows[1].ResetsAt!.Value.UtcDateTime);
        Assert.False(result.Provider.Windows[0].IsExpiry);
    }

    [Fact]
    public void ParseMinimax_没有end时间字段_重置时间为null()
    {
        var body = """
        { "model_remains": [ { "model_name": "general", "current_interval_remaining_percent": 62 } ],
          "base_resp": { "status_code": 0 } }
        """;

        var result = TokenUsageParser.ParseMinimax(body);

        Assert.True(result.Ok);
        Assert.Null(result.Provider!.Windows[0].ResetsAt);
    }

    [Fact]
    public void ParseMinimax_混入video条目_只取general()
    {
        var body = """
        {
          "model_remains": [
            { "model_name": "video", "current_interval_remaining_percent": 5 },
            { "model_name": "general", "current_interval_remaining_percent": 50 }
          ],
          "base_resp": { "status_code": 0 }
        }
        """;

        var result = TokenUsageParser.ParseMinimax(body);

        Assert.True(result.Ok);
        Assert.Equal(50, result.Provider!.Windows[0].UsedPercent);
    }

    [Fact]
    public void ParseMinimax_没有general_兜底取非video条目()
    {
        var body = """
        {
          "model_remains": [
            { "model_name": "video", "current_interval_remaining_percent": 5 },
            { "model_name": "text", "current_interval_remaining_percent": 90 }
          ],
          "base_resp": { "status_code": 0 }
        }
        """;

        var result = TokenUsageParser.ParseMinimax(body);

        Assert.True(result.Ok);
        Assert.Equal(10, result.Provider!.Windows[0].UsedPercent);
    }

    [Fact]
    public void ParseMinimax_周状态为3_无周限额不展示()
    {
        var body = """
        {
          "model_remains": [
            { "model_name": "general", "current_interval_remaining_percent": 50,
              "current_weekly_remaining_percent": 20, "current_weekly_status": 3 }
          ],
          "base_resp": { "status_code": 0 }
        }
        """;

        var result = TokenUsageParser.ParseMinimax(body);

        Assert.True(result.Ok);
        Assert.Single(result.Provider!.Windows);
        Assert.Equal("5h", result.Provider.Windows[0].Label);
    }

    [Fact]
    public void ParseMinimax_周状态为2_额度已用尽照常展示()
    {
        var body = """
        {
          "model_remains": [
            { "model_name": "general", "current_interval_remaining_percent": 50,
              "current_weekly_remaining_percent": 0, "current_weekly_status": 2 }
          ],
          "base_resp": { "status_code": 0 }
        }
        """;

        var result = TokenUsageParser.ParseMinimax(body);

        Assert.True(result.Ok);
        Assert.Equal(2, result.Provider!.Windows.Count);
        Assert.Equal(100, result.Provider.Windows[1].UsedPercent);
    }

    [Fact]
    public void ParseMinimax_count字段是剩余不是已用_反推百分比()
    {
        // 坑：current_interval_usage_count 表示**剩余**（名字是误导的），
        // total=1000、usage_count=250 → 已用 75%。
        var body = """
        {
          "model_remains": [
            { "model_name": "general", "current_interval_total_count": 1000,
              "current_interval_usage_count": 250 }
          ],
          "base_resp": { "status_code": 0 }
        }
        """;

        var result = TokenUsageParser.ParseMinimax(body);

        Assert.True(result.Ok);
        Assert.Equal(75, result.Provider!.Windows[0].UsedPercent);
        Assert.Equal(25, result.Provider.Windows[0].RemainingPercent);
    }

    [Theory]
    [InlineData(1004, "login fail")]
    [InlineData(2001, "unauthorized request")]
    public void ParseMinimax_业务错误是鉴权失败_报Key无效(int code, string message)
    {
        // 坑：HTTP 200 + base_resp.status_code != 0 才是业务错误；1004 = Key 不认。
        var body = $$"""
        { "model_remains": [], "base_resp": { "status_code": {{code}}, "status_msg": "{{message}}" } }
        """;

        var result = TokenUsageParser.ParseMinimax(body);

        Assert.False(result.Ok);
        Assert.Equal("Key 无效或与所选区域不匹配", result.Error);
    }

    [Fact]
    public void ParseMinimax_业务错误是别的_报接口报错()
    {
        var body = """{ "model_remains": [], "base_resp": { "status_code": 2001, "status_msg": "quota exceeded" } }""";

        var result = TokenUsageParser.ParseMinimax(body);

        Assert.Equal("接口报错：quota exceeded", result.Error);
    }

    [Fact]
    public void ParseMinimax_业务错误没有消息_报状态码()
    {
        var body = """{ "model_remains": [], "base_resp": { "status_code": 2001 } }""";

        var result = TokenUsageParser.ParseMinimax(body);

        Assert.Equal("接口报错：status_code=2001", result.Error);
    }

    [Fact]
    public void ParseMinimax_没有model_remains_报没数据()
    {
        var body = """{ "base_resp": { "status_code": 0 } }""";

        var result = TokenUsageParser.ParseMinimax(body);

        Assert.Equal("返回内容里没有用量数据", result.Error);
    }

    [Fact]
    public void ParseMinimax_全是video条目_报没有可用模型()
    {
        var body = """
        { "model_remains": [ { "model_name": "video", "current_interval_remaining_percent": 5 } ],
          "base_resp": { "status_code": 0 } }
        """;

        var result = TokenUsageParser.ParseMinimax(body);

        Assert.Equal("返回内容里没有可用模型条目", result.Error);
    }

    [Fact]
    public void ParseMinimax_没有可识别的额度字段_报没有额度窗口()
    {
        var body = """{ "model_remains": [ { "model_name": "general", "foo": 1 } ], "base_resp": { "status_code": 0 } }""";

        var result = TokenUsageParser.ParseMinimax(body);

        Assert.Equal("返回内容里没有可展示的额度窗口", result.Error);
    }

    [Fact]
    public void ParseMinimax_不是JSON_报返回不是JSON()
    {
        var result = TokenUsageParser.ParseMinimax("<html>502</html>");

        Assert.Equal("返回内容不是 JSON", result.Error);
    }

    [Fact]
    public void ParseMinimax_空响应_报空()
    {
        var result = TokenUsageParser.ParseMinimax(null);

        Assert.Equal("返回内容是空的", result.Error);
    }

    // ---- MiMo -----------------------------------------------------------------

    [Fact]
    public void ParseMimo_标准响应_月窗口与剩余Credits()
    {
        var body = """
        {
          "plan_code": "pro",
          "quota": { "total_credits": 1000000000, "used_credits": 420000000, "remaining_credits": 580000000 },
          "period": { "end_at": "2026-12-31 00:00:00" }
        }
        """;

        var result = TokenUsageParser.ParseMimo(body);

        Assert.True(result.Ok);
        Assert.Equal("mimo", result.Provider!.Id);
        Assert.Equal("MiMo", result.Provider.Name);
        var window = Assert.Single(result.Provider.Windows);
        Assert.Equal("月", window.Label);
        Assert.Equal(42, window.UsedPercent!.Value, 6);
        Assert.Equal(58, window.RemainingPercent!.Value, 6);
        Assert.Equal(580000000, result.Provider.RemainingCredits);

        // 周期结束时间：无时区的 UTC 字符串要补 Z 解析（与 JS parseMimoTime 同规则）。
        Assert.True(window.IsExpiry);
        Assert.Equal(
            new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc),
            window.ResetsAt!.Value.UtcDateTime);
    }

    [Fact]
    public void ParseMimo_时间带时区后缀_按字面时区解析()
    {
        var body = """{ "quota": { "total_credits": 100, "used_credits": 30 }, "period": { "end_at": "2026-12-31 00:00:00+08:00" } }""";

        var result = TokenUsageParser.ParseMimo(body);

        Assert.Equal(
            new DateTime(2026, 12, 30, 16, 0, 0, DateTimeKind.Utc),
            result.Provider!.Windows[0].ResetsAt!.Value.UtcDateTime);
    }

    [Fact]
    public void ParseMimo_时间看不懂_重置时间为null()
    {
        var body = """{ "quota": { "total_credits": 100, "used_credits": 30 }, "period": { "end_at": "tomorrow" } }""";

        var result = TokenUsageParser.ParseMimo(body);

        Assert.True(result.Ok);
        Assert.Null(result.Provider!.Windows[0].ResetsAt);
    }

    [Fact]
    public void ParseMimo_鉴权失败_报Key无效()
    {
        var body = """{ "error": { "message": "Invalid API key.", "code": "invalid_api_key" } }""";

        var result = TokenUsageParser.ParseMimo(body);

        Assert.Equal("Key 无效或与所选区域不匹配", result.Error);
    }

    [Fact]
    public void ParseMimo_别的错误_透传消息()
    {
        var body = """{ "error": { "message": "rate limited" } }""";

        var result = TokenUsageParser.ParseMimo(body);

        Assert.Equal("rate limited", result.Error);
    }

    [Fact]
    public void ParseMimo_没有quota_报没额度信息()
    {
        var result = TokenUsageParser.ParseMimo("{}");

        Assert.Equal("返回内容里没有额度信息", result.Error);
    }

    [Fact]
    public void ParseMimo_额度字段看不懂_报错()
    {
        var body = """{ "quota": { "total_credits": 0, "used_credits": 0 } }""";

        var result = TokenUsageParser.ParseMimo(body);

        Assert.Equal("返回内容里的额度字段看不懂", result.Error);
    }

    [Fact]
    public void ParseMimo_没有remaining_credits_百分比照常解析()
    {
        var body = """{ "quota": { "total_credits": 100, "used_credits": 30 } }""";

        var result = TokenUsageParser.ParseMimo(body);

        Assert.True(result.Ok);
        Assert.Null(result.Provider!.RemainingCredits);
        Assert.Equal(70, result.Provider.Windows[0].RemainingPercent!.Value, 6);
    }

    // ---- 周期时长（2026-12-24：托盘条形的时间进度标记要用，与插件 JS 的 durationMs 同口径）----

    [Fact]
    public void ParseMinimax_窗口带周期时长_5h与周()
    {
        var body = """
            {
              "base_resp": { "status_code": 0, "status_msg": "success" },
              "model_remains": [
                {
                  "model_name": "general",
                  "current_interval_remaining_percent": 57,
                  "end_time": 4102444800000,
                  "current_weekly_status": 1,
                  "current_weekly_remaining_percent": 94,
                  "weekly_end_time": 4102444800000
                }
              ]
            }
            """;

        var windows = TokenUsageParser.ParseMinimax(body).Provider!.Windows;

        Assert.Equal(TimeSpan.FromHours(5), windows[0].Duration);
        Assert.Equal(TimeSpan.FromDays(7), windows[1].Duration);
    }

    [Fact]
    public void ParseMimo_有period起止_算出周期时长_没给start_at则无()
    {
        var withStart = """{ "quota": { "total_credits": 100, "used_credits": 30 }, "period": { "start_at": "2099-12-01 00:00:00", "end_at": "2099-12-31 00:00:00" } }""";
        var withoutStart = """{ "quota": { "total_credits": 100, "used_credits": 30 }, "period": { "end_at": "2099-12-31T00:00:00Z" } }""";

        Assert.Equal(TimeSpan.FromDays(30), TokenUsageParser.ParseMimo(withStart).Provider!.Windows[0].Duration);
        Assert.Null(TokenUsageParser.ParseMimo(withoutStart).Provider!.Windows[0].Duration);
    }

    [Fact]
    public void ParseGlm_按unit与number换算周期时长_月限额不知道时长()
    {
        var body = """
            {
              "code": 200, "success": true,
              "data": {
                "limits": [
                  { "type": "TOKENS_LIMIT", "unit": 3, "number": 5, "percentage": 68, "nextResetTime": 4102444800000 },
                  { "type": "TOKENS_LIMIT", "unit": 6, "number": 1, "percentage": 31, "nextResetTime": 4102444800000 },
                  { "type": "TIME_LIMIT", "unit": 5, "number": 1, "usage": 1000, "remaining": 800, "percentage": 20, "nextResetTime": 4102444800000 }
                ]
              }
            }
            """;

        var windows = TokenUsageParser.ParseGlm(body).Provider!.Windows;

        Assert.Equal(TimeSpan.FromHours(5), windows[0].Duration);
        Assert.Equal(TimeSpan.FromDays(7), windows[1].Duration);
        Assert.Null(windows[2].Duration);
    }

    [Fact]
    public void ParseKimiCode_比例池带周期时长_5h周与月()
    {
        var body = """
            {
              "usages": {
                "limit_5h": { "used_ratio": 0.22, "reset_time": "2099-12-31T23:59:59Z" },
                "limit_7d": { "used_ratio": 0.35, "reset_time": "2099-12-31T23:59:59Z" },
                "limit_month_total": { "used_ratio": 0.5, "reset_time": "2099-12-31T23:59:59Z" }
              }
            }
            """;

        var windows = TokenUsageParser.ParseKimiCode(body).Provider!.Windows;

        Assert.Equal(TimeSpan.FromHours(5), windows[0].Duration);
        Assert.Equal(TimeSpan.FromDays(7), windows[1].Duration);
        Assert.Equal(TimeSpan.FromDays(30), windows[2].Duration);
    }

    [Fact]
    public void ParseStepfun_到期类窗口_不知道周期时长()
    {
        var body = """{ "quota": { "credit_buckets": [ { "type": "subscription", "total": 100, "remaining": 70, "expires_at_ms": 4102444800000 } ] } }""";

        var windows = TokenUsageParser.ParseStepfun(body).Provider!.Windows;

        Assert.Null(windows[0].Duration);
    }
}
