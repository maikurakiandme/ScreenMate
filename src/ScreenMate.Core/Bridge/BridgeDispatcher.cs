using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ScreenMate.Core.Diagnostics;

namespace ScreenMate.Core.Bridge;

/// <summary>
/// 桥调用方身份（R8 插件隔离，docs/archive/11-plugin-market.md §6.2）：由**宿主**按消息来源决定，
/// 与插件在 payload 里自报的 <c>pluginId</c> 无关。
/// <list type="bullet">
/// <item>插件 iframe 调用：<see cref="ForPlugin" /> → 宿主用反查到的真实 pluginId 覆盖参数里的
/// <c>pluginId</c>（冒用别人的 id 不再生效），并禁止调布局类方法（那些只给宿主页面用）；</item>
/// <item>宿主页面（<c>screenmate.local</c>）调用：<see cref="ForHostPage" /> → 只允许白名单方法
/// （当前只有布局类方法），防止页面被注入后借桥生事。</item>
/// </list>
/// </summary>
public sealed record BridgeCaller
{
    /// <summary>真实插件 id（由消息来源 host 反查；null = 宿主页面 / 未认证）。</summary>
    public string? PluginId { get; init; }

    /// <summary>允许调用的方法白名单（null = 不限制）。</summary>
    public IReadOnlySet<string>? AllowedMethods { get; init; }

    /// <summary>只有宿主页面能调的方法（插件一律拒绝）：编辑布局回传 / 取消 / 重置 / 偏好 / 编辑模式插件开关。</summary>
    public static readonly IReadOnlySet<string> HostOnlyMethods =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "layout.save",
            "layout.cancel",
            "layout.reset",
            "layout.prefs",
            "plugins.listAvailable",
            "plugins.setEnabled",
        };

    /// <summary>宿主页面允许调用的方法：布局类 + 编辑模式插件开关 + 页面日志（<c>log</c>，插件也能调，所以不算插件专属）。</summary>
    public static readonly IReadOnlySet<string> HostPageMethods =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "layout.save",
            "layout.cancel",
            "layout.reset",
            "layout.prefs",
            "plugins.listAvailable",
            "plugins.setEnabled",
            "log",
        };

    /// <summary>已认证的插件调用方。</summary>
    public static BridgeCaller ForPlugin(string pluginId) => new() { PluginId = pluginId };

    /// <summary>宿主页面调用方（只允许 <see cref="HostPageMethods" />）。</summary>
    public static BridgeCaller ForHostPage() => new() { AllowedMethods = HostPageMethods };
}

/// <summary>
/// 数据桥分发：把插件的 bridge.call / bridge.batch 请求路由到宿主实现的方法，并回送结果。
/// 协议见 docs/design/02-plugin-api-v1.md：
/// <list type="bullet">
/// <item>单次：请求 <c>{ type:"bridge.call", id, payload:{ method, params } }</c>，
/// 响应 <c>{ id, payload }</c> 或 <c>{ id, error }</c>；</item>
/// <item>批量（SDK v2，docs/research/10）：请求 <c>{ type:"bridge.batch", calls:[{ id, method, params }] }</c>，
/// 响应 <c>{ type:"bridge.results", results:[{ id, payload }|{ id, error }] }</c>。
/// 同一批里方法 + 参数（忽略 pluginId）相同的调用只执行一次并复用结果
/// （N 张系统监控卡同时拉 <c>system.stats</c> 不再触发 N 份快照序列化）。</item>
/// </list>
/// </summary>
public sealed class BridgeDispatcher
{
    private sealed record MethodEntry(
        Func<JsonElement, object?>? Sync,
        Func<JsonElement, Task<object?>>? Async,
        string? Permission);

    private readonly Dictionary<string, MethodEntry> _methods = new(StringComparer.Ordinal);
    private readonly IAppLog _log;

    public BridgeDispatcher(IAppLog log)
    {
        _log = log;
    }

    /// <summary>根据插件 id 查权限清单（null = 未登录插件，视为无权限）。</summary>
    public Func<string?, IReadOnlyList<string>>? PermissionResolver { get; set; }

    /// <summary>注册一个同步桥方法；requiredPermission 非空时按插件权限校验。</summary>
    public void Register(string method, Func<JsonElement, object?> handler, string? requiredPermission = null)
        => _methods[method] = new MethodEntry(handler, null, requiredPermission);

    /// <summary>注册一个异步桥方法（如 net.fetch）。</summary>
    public void RegisterAsync(string method, Func<JsonElement, Task<object?>> handler, string? requiredPermission = null)
        => _methods[method] = new MethodEntry(null, handler, requiredPermission);

    /// <summary>
    /// 处理一条来自仪表盘 / 插件 iframe 的消息；respond 负责把响应 JSON 回送。
    /// <paramref name="caller" /> 非空时按其身份覆盖 <c>pluginId</c> 并校验方法白名单（R8，推荐总是传）；
    /// null 保留给旧测试（不做身份覆盖）。
    /// </summary>
    public async Task HandleAsync(string messageJson, Action<string> respond, BridgeCaller? caller = null)
    {
        try
        {
            using var doc = JsonDocument.Parse(messageJson);
            var root = doc.RootElement;

            var type = root.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String
                ? typeEl.GetString()
                : string.Empty;

            if (type == "bridge.batch")
            {
                await HandleBatchAsync(root, respond, caller);
                return;
            }

            if (type != "bridge.call")
            {
                return;
            }

            string? id = null;
            if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
            {
                id = idEl.GetString();
            }

            var method = root.TryGetProperty("payload", out var payload)
                && payload.TryGetProperty("method", out var m)
                && m.ValueKind == JsonValueKind.String
                    ? m.GetString()!
                    : string.Empty;

            var rawParameters = root.TryGetProperty("payload", out var p) && p.TryGetProperty("params", out var ps)
                ? ps.Clone()
                : default;

            var (parameters, prepareError) = PrepareCall(method, rawParameters, caller);
            var (result, error) = prepareError is not null
                ? (null, prepareError)
                : await ExecuteAsync(method, parameters);

            respond(error is null
                ? JsonSerializer.Serialize(new { id, payload = result })
                : JsonSerializer.Serialize(new { id, error }));
        }
        catch (Exception ex)
        {
            _log.Error("数据桥调用失败。", ex);
            respond(JsonSerializer.Serialize(new { error = ex.Message }));
        }
    }

    private async Task HandleBatchAsync(JsonElement root, Action<string> respond, BridgeCaller? caller)
    {
        var results = new List<object>();

        if (root.TryGetProperty("calls", out var calls) && calls.ValueKind == JsonValueKind.Array)
        {
            // 同批去重：key = 方法 + 参数（忽略 pluginId）→ 已完成调用的结果。
            var cache = new Dictionary<string, (object? Payload, string? Error)>(StringComparer.Ordinal);
            foreach (var call in calls.EnumerateArray())
            {
                if (call.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var id = call.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                    ? idEl.GetString()
                    : null;
                var method = call.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String
                    ? m.GetString()!
                    : string.Empty;
                var rawParameters = call.TryGetProperty("params", out var ps) ? ps.Clone() : default;
                var (parameters, prepareError) = PrepareCall(method, rawParameters, caller);

                (object? Payload, string? Error) outcome;
                if (prepareError is not null)
                {
                    outcome = (null, prepareError);
                }
                else if (!_methods.TryGetValue(method, out var entry))
                {
                    outcome = (null, $"宿主未实现方法：{method}");
                }
                else if (CheckPermission(entry, parameters) is { } denied)
                {
                    // 权限按调用逐条校验：不能因为同批里有别的插件调过相同方法就放行。
                    outcome = (null, denied);
                }
                else
                {
                    var key = DedupeKey(method, parameters);
                    if (!cache.TryGetValue(key, out outcome))
                    {
                        outcome = await InvokeAsync(entry, parameters);
                        cache[key] = outcome;
                    }
                }

                results.Add(outcome.Error is null
                    ? new { id, payload = outcome.Payload }
                    : new { id, error = outcome.Error });
            }
        }

        respond(JsonSerializer.Serialize(new { type = "bridge.results", results }));
    }

    /// <summary>执行一次桥方法（单次调用路径）：权限校验 + 异常兜底，返回 (结果, 错误) 二元组。</summary>
    private async Task<(object? Payload, string? Error)> ExecuteAsync(string method, JsonElement parameters)
    {
        if (!_methods.TryGetValue(method, out var entry))
        {
            return (null, $"宿主未实现方法：{method}");
        }

        if (CheckPermission(entry, parameters) is { } denied)
        {
            return (null, denied);
        }

        return await InvokeAsync(entry, parameters);
    }

    /// <summary>权限校验：插件必须声明对应权限才能调用（v1 白名单：time / system-stats / net）。</summary>
    /// <returns>缺权限时返回错误文案；有权限返回 null。</returns>
    private string? CheckPermission(MethodEntry entry, JsonElement parameters)
    {
        if (entry.Permission is null)
        {
            return null;
        }

        var pluginId = ReadPluginId(parameters);
        var permissions = PermissionResolver?.Invoke(pluginId) ?? Array.Empty<string>();
        return permissions.Contains(entry.Permission, StringComparer.OrdinalIgnoreCase)
            ? null
            : $"插件缺少权限：{entry.Permission}";
    }

    private async Task<(object? Payload, string? Error)> InvokeAsync(MethodEntry entry, JsonElement parameters)
    {
        try
        {
            object? result = entry.Sync is not null
                ? entry.Sync(parameters)
                : await entry.Async!(parameters);

            return (result, null);
        }
        catch (Exception ex)
        {
            _log.Error("数据桥调用失败。", ex);
            return (null, ex.Message);
        }
    }

    /// <summary>
    /// 按调用方身份准备参数（R8）：插件调用 → 用真实 pluginId 覆盖 payload 里的 pluginId 并拒调宿主页面专属方法；
    /// 宿主页面调用 → 只放行白名单方法。caller = null（旧测试）不做任何改写。
    /// </summary>
    private static (JsonElement Parameters, string? Error) PrepareCall(
        string method,
        JsonElement parameters,
        BridgeCaller? caller)
    {
        if (caller is null)
        {
            return (parameters, null);
        }

        if (caller.AllowedMethods is { } allowed && !allowed.Contains(method))
        {
            return (parameters, $"方法不可用：{method}");
        }

        if (caller.PluginId is { Length: > 0 } pluginId)
        {
            if (BridgeCaller.HostOnlyMethods.Contains(method))
            {
                return (parameters, $"插件不能调用：{method}");
            }

            return (InjectPluginId(parameters, pluginId), null);
        }

        return (parameters, null);
    }

    /// <summary>用已认证的 pluginId 覆盖参数里的同名属性（无论插件自报什么）。</summary>
    private static JsonElement InjectPluginId(JsonElement parameters, string pluginId)
    {
        var obj = new JsonObject();
        if (parameters.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in parameters.EnumerateObject())
            {
                if (string.Equals(property.Name, "pluginId", StringComparison.Ordinal))
                {
                    continue;
                }

                obj[property.Name] = JsonNode.Parse(property.Value.GetRawText());
            }
        }

        obj["pluginId"] = pluginId;
        using var doc = JsonDocument.Parse(obj.ToJsonString());
        return doc.RootElement.Clone();
    }

    private static string? ReadPluginId(JsonElement parameters)
        => parameters.ValueKind == JsonValueKind.Object
            && parameters.TryGetProperty("pluginId", out var id)
            && id.ValueKind == JsonValueKind.String
                ? id.GetString()
                : null;

    /// <summary>批量内去重键：方法 + 参数（按声明顺序拼接，跳过 pluginId）。</summary>
    private static string DedupeKey(string method, JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object)
        {
            return method + "|" + parameters.GetRawText();
        }

        var sb = new StringBuilder(method);
        foreach (var property in parameters.EnumerateObject())
        {
            if (string.Equals(property.Name, "pluginId", StringComparison.Ordinal))
            {
                continue;
            }

            sb.Append('|').Append(property.Name).Append('=').Append(property.Value.GetRawText());
        }

        return sb.ToString();
    }
}
