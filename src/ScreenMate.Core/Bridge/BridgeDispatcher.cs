using System.Text.Json;
using ScreenMate.Core.Diagnostics;

namespace ScreenMate.Core.Bridge;

/// <summary>
/// 数据桥分发：把插件的 bridge.call 请求路由到宿主实现的方法，并回送结果。
/// 协议见 docs/design/02-plugin-api-v1.md：请求 { type:"bridge.call", id, payload:{ method, params } }，
/// 响应 { id, payload } 或 { id, error }。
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
        string? id = null;
        try
        {
            using var doc = JsonDocument.Parse(messageJson);
            var root = doc.RootElement;

            if (!root.TryGetProperty("type", out var type) || type.GetString() != "bridge.call")
            {
                return;
            }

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

            if (!_methods.TryGetValue(method, out var entry))
            {
                respond(JsonSerializer.Serialize(new { id, error = $"宿主未实现方法：{method}" }));
                return;
            }

            // 权限校验：插件必须声明对应权限才能调用（v1 白名单：time / system-stats / net）。
            if (entry.Permission is not null)
            {
                var pluginId = ReadPluginId(root);
                var permissions = PermissionResolver?.Invoke(pluginId) ?? Array.Empty<string>();
                if (!permissions.Contains(entry.Permission, StringComparer.OrdinalIgnoreCase))
                {
                    respond(JsonSerializer.Serialize(new { id, error = $"插件缺少权限：{entry.Permission}" }));
                    return;
                }
            }

            object? result = entry.Sync is not null
                ? entry.Sync(parameters)
                : await entry.Async!(parameters);

            respond(JsonSerializer.Serialize(new { id, payload = result }));
        }
        catch (Exception ex)
        {
            _log.Error("数据桥调用失败。", ex);
            respond(JsonSerializer.Serialize(new { id, error = ex.Message }));
        }
    }

    private static string? ReadPluginId(JsonElement root)
    {
        if (root.TryGetProperty("payload", out var payload)
            && payload.ValueKind == JsonValueKind.Object
            && payload.TryGetProperty("params", out var parameters)
            && parameters.ValueKind == JsonValueKind.Object
            && parameters.TryGetProperty("pluginId", out var id)
            && id.ValueKind == JsonValueKind.String)
        {
            return id.GetString();
        }

        return null;
    }
}
