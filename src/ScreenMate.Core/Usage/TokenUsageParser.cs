using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScreenMate.Core.Usage;

/// <summary>
/// Token 订阅额度响应的纯解析（托盘用量提示用）。
///
/// <para><b>与 <c>plugins/token-usage/index.js</c> 的解析是孪生实现，改一处必须同步另一处</b>：
/// 副屏仪表盘由插件 JS 自己取数自己解析，托盘提示由宿主取数后用这里的解析
/// （正常模式下 WebView2 不运行、插件 JS 不执行，托盘数据只能宿主自己拿）。
/// 数据契约与踩坑记录见 docs/design/12-token-usage-plugin.md。</para>
///
/// <para>纯逻辑（不碰网络），所以能被单测覆盖。解析踩过的坑（都有测试钉住）：</para>
/// <list type="bullet">
/// <item>2026-06-01 后 <c>current_interval_*_count</c> 恒为 0，只能用 <c>*_remaining_percent</c>；</item>
/// <item><c>current_interval_usage_count</c> 名字是误导的，它表示<b>剩余</b>不是已用；</item>
/// <item><c>model_remains</c> 里混着 video 条目，优先取 <c>model_name == "general"</c>；</item>
/// <item><c>base_resp.status_code != 0</c> 是业务错误（HTTP 仍 200），1004 = Key 不认；</item>
/// <item><c>current_weekly_status == 3</c> 表示无周限额（不展示），1/2 照常展示。</item>
/// </list>
/// </summary>
public static class TokenUsageParser
{
    /// <summary>鉴权失败的识别（与插件 JS 一致：错误文案命中关键词或状态码 1004）。</summary>
    private static readonly Regex AuthFailurePattern = new(
        "login fail|unauthorized|invalid",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>MiMo 鉴权失败的识别。</summary>
    private static readonly Regex MimoAuthFailurePattern = new(
        "invalid api key",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>MiniMax（M Plan）的 <c>/v1/token_plan/remains</c> 响应体。</summary>
    public static TokenUsageParseResult ParseMinimax(string? body)
    {
        if (!TryParseJson(body, out var root, out var jsonError))
        {
            return TokenUsageParseResult.Fail(jsonError!);
        }

        // 业务错误：HTTP 200 也可能失败（base_resp.status_code != 0）。
        if (root.TryGetProperty("base_resp", out var baseResp) && baseResp.ValueKind == JsonValueKind.Object
            && TryGetNumber(baseResp, "status_code", out var code) && code != 0)
        {
            var message = TryGetString(baseResp, "status_msg");
            if (string.IsNullOrWhiteSpace(message))
            {
                message = "status_code=" + ((long)code).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            return TokenUsageParseResult.Fail(
                AuthFailurePattern.IsMatch(message) || code == 1004
                    ? "Key 无效或与所选区域不匹配"
                    : "接口报错：" + message);
        }

        if (!root.TryGetProperty("model_remains", out var remains) || remains.ValueKind != JsonValueKind.Array)
        {
            return TokenUsageParseResult.Fail("返回内容里没有用量数据");
        }

        // 只取 general（文本模型）；video 等条目是别的模型，不该混进来。
        var item = FindModel(remains, "general") ?? FindNonVideoModel(remains);
        if (item is null)
        {
            return TokenUsageParseResult.Fail(remains.GetArrayLength() == 0
                ? "返回内容里没有用量数据"
                : "返回内容里没有可用模型条目");
        }

        var windows = new List<UsageWindow>();

        // end_time = 5h 窗口的重置时刻（毫秒时间戳）。
        var interval = WindowUsage(item.Value, "current_interval");
        if (interval is not null)
        {
            windows.Add(interval with { Label = "5h", ResetsAt = ReadEpochMs(item.Value, "end_time") });
        }

        // 周窗口：status=3 = 无周限额（不展示）；1 正常计时、2 已用尽都照常显示；
        // 老接口形态没有 status 字段 → 只要能解析出百分比就照常显示。
        if (!TryGetNumber(item.Value, "current_weekly_status", out var weeklyStatus) || weeklyStatus != 3)
        {
            var weekly = WindowUsage(item.Value, "current_weekly");
            if (weekly is not null)
            {
                windows.Add(weekly with { Label = "周", ResetsAt = ReadEpochMs(item.Value, "weekly_end_time") });
            }
        }

        return windows.Count == 0
            ? TokenUsageParseResult.Fail("返回内容里没有可展示的额度窗口")
            : TokenUsageParseResult.Success(
                new UsageProvider("minimax", "MiniMax", windows, BrandColor: "#FF6452"));
    }

    /// <summary>MiMo（Token Plan）的 <c>/v1/platform/token_plan</c> 响应体。</summary>
    public static TokenUsageParseResult ParseMimo(string? body)
    {
        if (!TryParseJson(body, out var root, out var jsonError))
        {
            return TokenUsageParseResult.Fail(jsonError!);
        }

        // 业务错误：{"error":{"message":"Invalid API key.","code":"invalid_api_key"}}
        if (root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null)
        {
            var message = (error.ValueKind == JsonValueKind.Object ? TryGetString(error, "message") : null) is { Length: > 0 } m
                ? m
                : "服务端拒绝了该 Key";
            return TokenUsageParseResult.Fail(
                MimoAuthFailurePattern.IsMatch(message) ? "Key 无效或与所选区域不匹配" : message);
        }

        if (!root.TryGetProperty("quota", out var quota) || quota.ValueKind != JsonValueKind.Object)
        {
            return TokenUsageParseResult.Fail("返回内容里没有额度信息");
        }

        var total = TryGetNumber(quota, "total_credits", out var t) ? t : (double?)null;
        var used = TryGetNumber(quota, "used_credits", out var u) ? u : (double?)null;
        if (total is null || used is null || total <= 0)
        {
            return TokenUsageParseResult.Fail("返回内容里的额度字段看不懂");
        }

        // 「剩 X Credits」用 remaining_credits 字段；百分比按 used/total 算（与 JS 一致）。
        var remaining = TryGetNumber(quota, "remaining_credits", out var r) ? r : (double?)null;

        var window = new UsageWindow(
            "月",
            ClampPercent(used.Value / total.Value * 100),
            ClampPercent((total.Value - used.Value) / total.Value * 100),
            ResetsAt: root.TryGetProperty("period", out var period) && period.ValueKind == JsonValueKind.Object
                ? ParseMimoTime(TryGetString(period, "end_at"))
                : null,
            IsExpiry: true);

        return TokenUsageParseResult.Success(
            new UsageProvider("mimo", "MiMo", new[] { window }, remaining, BrandColor: "#FB8147"));
    }

    // ---- 内部工具 -------------------------------------------------------------

    /// <summary>从某个窗口的字段里算出「已用百分比」。字段缺失或看不懂返回 null。</summary>
    private static UsageWindow? WindowUsage(JsonElement item, string prefix)
    {
        if (TryGetNumber(item, prefix + "_remaining_percent", out var remainingPercent))
        {
            remainingPercent = ClampPercent(remainingPercent);
            return new UsageWindow(string.Empty, 100 - remainingPercent, remainingPercent);
        }

        // count 字段是老接口形态，且 usage_count 表示**剩余**（名字是误导的）。
        if (TryGetNumber(item, prefix + "_total_count", out var total)
            && TryGetNumber(item, prefix + "_usage_count", out var remaining)
            && total > 0)
        {
            var used = Math.Max(0, Math.Min(total, total - remaining));
            return new UsageWindow(string.Empty, used / total * 100, (total - used) / total * 100);
        }

        return null;
    }

    private static JsonElement? FindModel(JsonElement remains, string modelName)
    {
        foreach (var entry in remains.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.Object
                && string.Equals(TryGetString(entry, "model_name"), modelName, StringComparison.Ordinal))
            {
                return entry;
            }
        }

        return null;
    }

    private static JsonElement? FindNonVideoModel(JsonElement remains)
    {
        foreach (var entry in remains.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.Object
                && !string.Equals(TryGetString(entry, "model_name"), "video", StringComparison.Ordinal))
            {
                return entry;
            }
        }

        return null;
    }

    private static bool TryParseJson(string? body, out JsonElement root, out string? error)
    {
        root = default;
        error = null;

        if (string.IsNullOrWhiteSpace(body))
        {
            error = "返回内容是空的";
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "返回内容不是 JSON 对象";
                return false;
            }

            root = doc.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            error = "返回内容不是 JSON";
            return false;
        }
    }

    private static bool TryGetNumber(JsonElement el, string name, out double value)
    {
        value = 0;
        return el.ValueKind == JsonValueKind.Object
            && el.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.Number
            && prop.TryGetDouble(out value);
    }

    private static string? TryGetString(JsonElement el, string name)
    {
        return el.ValueKind == JsonValueKind.Object
            && el.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    private static double ClampPercent(double value) => Math.Min(100, Math.Max(0, value));

    /// <summary>毫秒时间戳字段（MiniMax 的 end_time / weekly_end_time）→ 本地时间。</summary>
    private static DateTimeOffset? ReadEpochMs(JsonElement item, string name)
    {
        return TryGetNumber(item, name, out var ms) && ms > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms).ToLocalTime()
            : null;
    }

    /// <summary>
    /// MiMo 的时间解析（与插件 JS 的 parseMimoTime 同规则）：
    /// UTC 的 "YYYY-MM-DD HH:mm:ss"（无 T、无时区）必须补 Z 再解析，否则会被当本地时间。
    /// </summary>
    private static DateTimeOffset? ParseMimoTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = value.Trim();
        var iso = Regex.IsMatch(text, "Z$|[+-]\\d{2}:?\\d{2}$")
            ? text
            : text.Replace(' ', 'T') + "Z";

        return DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed.ToLocalTime()
            : null;
    }
}
