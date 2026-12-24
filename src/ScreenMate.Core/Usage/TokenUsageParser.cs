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
        "login fail|unauthorized|invalid|incorrect api key",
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

        // end_time = 5h 窗口的重置时刻（毫秒时间戳）；周期时长与插件 JS 同口径（durationMs）。
        var interval = WindowUsage(item.Value, "current_interval");
        if (interval is not null)
        {
            windows.Add(interval with
            {
                Label = "5h",
                ResetsAt = ReadEpochMs(item.Value, "end_time"),
                Duration = TimeSpan.FromHours(5),
            });
        }

        // 周窗口：status=3 = 无周限额（不展示）；1 正常计时、2 已用尽都照常显示；
        // 老接口形态没有 status 字段 → 只要能解析出百分比就照常显示。
        if (!TryGetNumber(item.Value, "current_weekly_status", out var weeklyStatus) || weeklyStatus != 3)
        {
            var weekly = WindowUsage(item.Value, "current_weekly");
            if (weekly is not null)
            {
                windows.Add(weekly with
                {
                    Label = "周",
                    ResetsAt = ReadEpochMs(item.Value, "weekly_end_time"),
                    Duration = TimeSpan.FromDays(7),
                });
            }
        }

        return windows.Count == 0
            ? TokenUsageParseResult.Fail("返回内容里没有可展示的额度窗口")
            : TokenUsageParseResult.Success(
                new UsageProvider("minimax", "MiniMax", windows));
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

        // period.start_at / end_at → 周期时长（与插件 JS 同口径；没给 start_at 就不知道时长）。
        DateTimeOffset? endAt = null;
        DateTimeOffset? startAt = null;
        if (root.TryGetProperty("period", out var period) && period.ValueKind == JsonValueKind.Object)
        {
            endAt = ParseMimoTime(TryGetString(period, "end_at"));
            startAt = ParseMimoTime(TryGetString(period, "start_at"));
        }

        var duration = startAt is not null && endAt is not null && endAt > startAt
            ? endAt - startAt
            : (TimeSpan?)null;

        var window = new UsageWindow(
            "月",
            ClampPercent(used.Value / total.Value * 100),
            ClampPercent((total.Value - used.Value) / total.Value * 100),
            ResetsAt: endAt,
            IsExpiry: true,
            Duration: duration);

        return TokenUsageParseResult.Success(
            new UsageProvider("mimo", "MiMo", new[] { window }, remaining));
    }

    /// <summary>智谱 GLM Coding Plan 的 <c>/api/monitor/usage/quota/limit</c> 响应体。</summary>
    public static TokenUsageParseResult ParseGlm(string? body)
    {
        if (!TryParseJson(body, out var root, out var jsonError))
        {
            return TokenUsageParseResult.Fail(jsonError!);
        }

        if (root.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.False)
        {
            var message = TryGetString(root, "msg") ?? TryGetString(root, "message") ?? "接口报错";
            return TokenUsageParseResult.Fail(AuthFailurePattern.IsMatch(message) ? AuthError : message);
        }

        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("limits", out var limits) || limits.ValueKind != JsonValueKind.Array)
        {
            return TokenUsageParseResult.Fail("返回内容里没有额度数据");
        }

        var windows = new List<UsageWindow>();
        foreach (var entry in limits.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var type = TryGetString(entry, "type") ?? string.Empty;
            var number = TryGetNumberish(entry, "number", out var n) ? n : (double?)null;
            var unit = TryGetNumberish(entry, "unit", out var u) ? u : (double?)null;
            var usedPercent = TryGetNumberish(entry, "percentage", out var p) ? ClampPercent(p) : (double?)null;
            if (usedPercent is null)
            {
                continue;
            }

            string? label = null;
            TimeSpan? duration = null;
            if (type is "TOKENS_LIMIT" or "CREDIT_LIMIT")
            {
                if (unit == 3 && number == 5)
                {
                    label = "5h";
                    duration = TimeSpan.FromHours(5);
                }
                else if (unit == 6 && number == 1)
                {
                    label = "周";
                    duration = TimeSpan.FromDays(7);
                }
                else if (unit == 3 && number > 0)
                {
                    label = ((long)number.Value).ToString(CultureInfo.InvariantCulture) + "h";
                    duration = TimeSpan.FromHours(number.Value);
                }
                else if (unit == 6 && number > 0)
                {
                    label = ((long)number.Value).ToString(CultureInfo.InvariantCulture) + "周";
                    duration = TimeSpan.FromDays(number.Value * 7);
                }
                else if (unit == 4 && number > 0)
                {
                    label = ((long)number.Value).ToString(CultureInfo.InvariantCulture) + "天";
                    duration = TimeSpan.FromDays(number.Value);
                }
            }
            else if (type == "TIME_LIMIT")
            {
                label = "月";
            }

            if (label is null)
            {
                continue;
            }

            var resetsAt = TryGetNumberish(entry, "nextResetTime", out var resetMs) && resetMs > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds((long)resetMs).ToLocalTime()
                : (DateTimeOffset?)null;

            string? detail = null;
            if (type == "TIME_LIMIT")
            {
                var quota = TryGetNumberish(entry, "usage", out var q) ? q : (double?)null;
                var left = TryGetNumberish(entry, "remaining", out var rem) ? rem : (double?)null;
                if (quota is not null && left is not null)
                {
                    detail = "剩 " + FormatCompactNumber(left.Value) + " / " + FormatCompactNumber(quota.Value);
                }
            }

            windows.Add(new UsageWindow(
                label,
                usedPercent.Value,
                100 - usedPercent.Value,
                resetsAt,
                Detail: detail,
                Duration: duration));
        }

        return windows.Count == 0
            ? TokenUsageParseResult.Fail("返回内容里没有可展示的额度窗口")
            : TokenUsageParseResult.Success(new UsageProvider("glm", "智谱 GLM", windows));
    }

    /// <summary>Kimi Code 的 <c>/coding/v1/usages</c> 响应体（新比例池 + 老请求数形态）。</summary>
    public static TokenUsageParseResult ParseKimiCode(string? body)
    {
        if (!TryParseJson(body, out var root, out var jsonError))
        {
            return TokenUsageParseResult.Fail(jsonError!);
        }

        if (root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null)
        {
            var message = (error.ValueKind == JsonValueKind.Object ? TryGetString(error, "message") : null) ?? "服务端拒绝了该 Key";
            return TokenUsageParseResult.Fail(AuthFailurePattern.IsMatch(message) ? AuthError : message);
        }

        var windows = new List<UsageWindow>();

        void Upsert(UsageWindow window)
        {
            var index = windows.FindIndex(w => string.Equals(w.Label, window.Label, StringComparison.Ordinal));
            if (index < 0)
            {
                windows.Add(window);
            }
            else if ((window.UsedPercent ?? 0) > (windows[index].UsedPercent ?? 0))
            {
                windows[index] = window;
            }
        }

        if (root.TryGetProperty("usages", out var usages) && usages.ValueKind == JsonValueKind.Object)
        {
            AddRatioPool(usages, "limit_5h", "5h", TimeSpan.FromHours(5));
            AddRatioPool(usages, "limit_7d", "周", TimeSpan.FromDays(7));
            AddRatioPool(usages, "limit_month_total", "月", TimeSpan.FromDays(30));
        }

        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            var usedPercent = KimiUsedPercent(usage);
            if (usedPercent is not null)
            {
                Upsert(new UsageWindow(
                    "周",
                    usedPercent.Value,
                    100 - usedPercent.Value,
                    ParseIsoTime(TryGetString(usage, "resetTime")),
                    Duration: TimeSpan.FromDays(7)));
            }
        }

        if (root.TryGetProperty("limits", out var limits) && limits.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in limits.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object
                    || !entry.TryGetProperty("detail", out var detail) || detail.ValueKind != JsonValueKind.Object
                    || !entry.TryGetProperty("window", out var window) || window.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var usedPercent = KimiUsedPercent(detail);
                var durationMs = KimiWindowDurationMs(window);
                if (usedPercent is null || durationMs is null)
                {
                    continue;
                }

                var label = durationMs >= 24 * 3600 * 1000
                    ? Math.Round(durationMs.Value / (24 * 3600 * 1000.0)).ToString(CultureInfo.InvariantCulture) + "d"
                    : Math.Round(durationMs.Value / (3600 * 1000.0)).ToString(CultureInfo.InvariantCulture) + "h";

                Upsert(new UsageWindow(
                    label,
                    usedPercent.Value,
                    100 - usedPercent.Value,
                    ParseIsoTime(TryGetString(detail, "resetTime")),
                    Duration: TimeSpan.FromMilliseconds(durationMs.Value)));
            }
        }

        return windows.Count == 0
            ? TokenUsageParseResult.Fail("返回内容里没有可展示的额度窗口")
            : TokenUsageParseResult.Success(new UsageProvider("kimicode", "Kimi Code", windows));

        void AddRatioPool(JsonElement container, string key, string label, TimeSpan duration)
        {
            if (!container.TryGetProperty(key, out var pool) || pool.ValueKind != JsonValueKind.Object
                || !TryGetNumberish(pool, "used_ratio", out var ratio) || ratio < 0)
            {
                return;
            }

            var usedPercent = ClampPercent(ratio <= 1 ? ratio * 100 : ratio);
            Upsert(new UsageWindow(
                label,
                usedPercent,
                100 - usedPercent,
                ParseIsoTime(TryGetString(pool, "reset_time")),
                Duration: duration));
        }
    }

    /// <summary>阶跃星辰 Step Plan 的 <c>/step_plan/v1/usage</c> 响应体。</summary>
    public static TokenUsageParseResult ParseStepfun(string? body)
    {
        if (!TryParseJson(body, out var root, out var jsonError))
        {
            return TokenUsageParseResult.Fail(jsonError!);
        }

        if (root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null)
        {
            var message = (error.ValueKind == JsonValueKind.Object ? TryGetString(error, "message") : null) ?? "服务端拒绝了该 Key";
            return TokenUsageParseResult.Fail(AuthFailurePattern.IsMatch(message) ? AuthError : message);
        }

        if (!root.TryGetProperty("quota", out var quota) || quota.ValueKind != JsonValueKind.Object
            || !quota.TryGetProperty("credit_buckets", out var buckets) || buckets.ValueKind != JsonValueKind.Array)
        {
            return TokenUsageParseResult.Fail("返回内容里没有 Credit 额度");
        }

        JsonElement? bucket = null;
        foreach (var item in buckets.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            bucket ??= item;
            if (string.Equals(TryGetString(item, "type"), "subscription", StringComparison.Ordinal))
            {
                bucket = item;
                break;
            }
        }

        if (bucket is null)
        {
            return TokenUsageParseResult.Fail("返回内容里没有 Credit 额度");
        }

        var total = TryGetNumberish(bucket.Value, "total", out var t) ? t : (double?)null;
        var remaining = TryGetNumberish(bucket.Value, "remaining", out var r) ? r : (double?)null;
        double? usedPercent = TryGetNumberish(bucket.Value, "used_percent", out var p) ? ClampPercent(p) : null;
        if (usedPercent is null && total is > 0 && remaining is not null)
        {
            usedPercent = ClampPercent((total.Value - remaining.Value) / total.Value * 100);
        }

        if (usedPercent is null)
        {
            return TokenUsageParseResult.Fail("返回内容里的额度字段看不懂");
        }

        var expiresAt = TryGetNumberish(bucket.Value, "expires_at_ms", out var bucketExpires) && bucketExpires > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)bucketExpires).ToLocalTime()
            : (DateTimeOffset?)null;

        var detail = remaining is null
            ? null
            : "剩 " + FormatCompactNumber(remaining.Value)
                + (total is null ? string.Empty : " / " + FormatCompactNumber(total.Value))
                + " Credits";

        var window = new UsageWindow(
            "月",
            usedPercent.Value,
            100 - usedPercent.Value,
            expiresAt,
            IsExpiry: true,
            Detail: detail);

        return TokenUsageParseResult.Success(new UsageProvider("stepfun", "阶跃星辰", new[] { window }));
    }

    /// <summary>DeepSeek 的 <c>/user/balance</c> 响应体（按量账户余额）。</summary>
    public static TokenUsageParseResult ParseDeepSeek(string? body)
    {
        if (!TryParseJson(body, out var root, out var jsonError))
        {
            return TokenUsageParseResult.Fail(jsonError!);
        }

        if (root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null)
        {
            var message = (error.ValueKind == JsonValueKind.Object ? TryGetString(error, "message") : null) ?? "服务端拒绝了该 Key";
            return TokenUsageParseResult.Fail(AuthFailurePattern.IsMatch(message) ? AuthError : message);
        }

        if (!root.TryGetProperty("balance_infos", out var infos) || infos.ValueKind != JsonValueKind.Array)
        {
            return TokenUsageParseResult.Fail("返回内容里没有余额信息");
        }

        JsonElement? chosen = null;
        foreach (var info in infos.EnumerateArray())
        {
            if (info.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            chosen ??= info;
            if (string.Equals(TryGetString(info, "currency"), "CNY", StringComparison.OrdinalIgnoreCase))
            {
                chosen = info;
                break;
            }
        }

        if (chosen is null || !TryGetNumberish(chosen.Value, "total_balance", out var total))
        {
            return TokenUsageParseResult.Fail("返回内容里的余额字段看不懂");
        }

        var currency = TryGetString(chosen.Value, "currency") ?? "CNY";
        var detail = FormatMoney(total, currency);
        var window = new UsageWindow("余额", null, null, Detail: detail);
        return TokenUsageParseResult.Success(new UsageProvider("deepseek", "DeepSeek", new[] { window }));
    }

    /// <summary>Kimi 开放平台（Moonshot）的 <c>/v1/users/me/balance</c> 响应体。</summary>
    public static TokenUsageParseResult ParseKimiBalance(string? body, string currency = "CNY")
    {
        if (!TryParseJson(body, out var root, out var jsonError))
        {
            return TokenUsageParseResult.Fail(jsonError!);
        }

        if (TryGetNumberish(root, "code", out var code) && code != 0)
        {
            var message = TryGetString(root, "message") ?? TryGetString(root, "msg") ?? ("接口报错（code " + ((long)code).ToString(CultureInfo.InvariantCulture) + "）");
            return TokenUsageParseResult.Fail(AuthFailurePattern.IsMatch(message) ? AuthError : message);
        }

        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
            || !TryGetNumberish(data, "available_balance", out var available))
        {
            return TokenUsageParseResult.Fail("返回内容里的余额字段看不懂");
        }

        var detail = FormatMoney(available, currency);
        var window = new UsageWindow("余额", null, null, Detail: detail);
        return TokenUsageParseResult.Success(new UsageProvider("kimi", "Kimi 开放平台", new[] { window }));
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

    private const string AuthError = "Key 无效或与所选区域不匹配";

    private static bool TryGetNumberish(JsonElement el, string name, out double value)
    {
        value = 0;
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var prop))
        {
            return false;
        }

        if (prop.ValueKind == JsonValueKind.Number)
        {
            return prop.TryGetDouble(out value);
        }

        return prop.ValueKind == JsonValueKind.String
            && double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static DateTimeOffset? ParseIsoTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = Regex.Replace(value.Trim(), @"(\.\d{3})\d+", "$1");
        if (!Regex.IsMatch(text, "Z$|[+-]\\d{2}:?\\d{2}$"))
        {
            text = text.Replace(' ', 'T') + "Z";
        }

        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed.ToLocalTime()
            : null;
    }

    private static double? KimiUsedPercent(JsonElement pool)
    {
        if (!TryGetNumberish(pool, "limit", out var limit) || limit <= 0)
        {
            return null;
        }

        double used;
        if (TryGetNumberish(pool, "used", out var usedValue))
        {
            used = usedValue;
        }
        else if (TryGetNumberish(pool, "remaining", out var remaining))
        {
            used = limit - remaining;
        }
        else
        {
            return null;
        }

        return ClampPercent(used / limit * 100);
    }

    private static double? KimiWindowDurationMs(JsonElement window)
    {
        if (!TryGetNumberish(window, "duration", out var duration) || duration <= 0)
        {
            return null;
        }

        var unit = (TryGetString(window, "timeUnit") ?? "TIME_UNIT_MINUTE").ToUpperInvariant();
        if (unit.EndsWith("DAY", StringComparison.Ordinal))
        {
            return duration * 24 * 3600 * 1000;
        }

        if (unit.EndsWith("HOUR", StringComparison.Ordinal))
        {
            return duration * 3600 * 1000;
        }

        if (unit.EndsWith("MINUTE", StringComparison.Ordinal))
        {
            return duration * 60 * 1000;
        }

        return null;
    }

    private static string FormatMoney(double value, string? currency)
    {
        var code = (currency ?? "CNY").ToUpperInvariant();
        var symbol = code == "CNY" ? "¥" : code == "USD" ? "$" : code + " ";
        var digits = Math.Abs(value) >= 1000 ? "0" : "0.00";
        return symbol + value.ToString(digits, CultureInfo.InvariantCulture);
    }

    private static string FormatCompactNumber(double value)
    {
        var abs = Math.Abs(value);
        if (abs >= 1e9)
        {
            return (value / 1e9).ToString(abs >= 1e10 ? "0" : "0.0", CultureInfo.InvariantCulture) + "B";
        }

        if (abs >= 1e6)
        {
            return (value / 1e6).ToString(abs >= 1e7 ? "0" : "0.0", CultureInfo.InvariantCulture) + "M";
        }

        if (abs >= 1e4)
        {
            return (value / 1e3).ToString(abs >= 1e5 ? "0" : "0.0", CultureInfo.InvariantCulture) + "K";
        }

        return Math.Round(value).ToString(CultureInfo.InvariantCulture);
    }
}
