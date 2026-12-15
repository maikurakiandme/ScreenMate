using System.Text;
using System.Text.Json;
using ScreenMate.Core.Diagnostics;

namespace ScreenMate.Core.Bridge;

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

    /// <summary>处理一条来自仪表盘的消息；respond 负责把响应 JSON 回送给页面。</summary>
    public async Task HandleAsync(string messageJson, Action<string> respond)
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
                await HandleBatchAsync(root, respond);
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

            var parameters = root.TryGetProperty("payload", out var p) && p.TryGetProperty("params", out var ps)
                ? ps.Clone()
                : default;

            var (result, error) = await ExecuteAsync(method, parameters);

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

    private async Task HandleBatchAsync(JsonElement root, Action<string> respond)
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
                var parameters = call.TryGetProperty("params", out var ps) ? ps.Clone() : default;

                (object? Payload, string? Error) outcome;
                if (!_methods.TryGetValue(method, out var entry))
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
