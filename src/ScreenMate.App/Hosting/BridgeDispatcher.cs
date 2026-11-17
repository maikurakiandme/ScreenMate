using System.Text.Json;
using ScreenMate.Core.Diagnostics;

namespace ScreenMate.App.Hosting;

/// <summary>
/// 数据桥分发：把插件的 bridge.call 请求路由到宿主实现的方法，并回送结果。
/// 协议见 docs/design/02-plugin-api-v1.md：请求 { type:"bridge.call", id, payload:{ method, params } }，
/// 响应 { id, payload } 或 { id, error }。
/// </summary>
public sealed class BridgeDispatcher
{
    private readonly Dictionary<string, Func<JsonElement, object?>> _methods = new(StringComparer.Ordinal);
    private readonly IAppLog _log;

    public BridgeDispatcher(IAppLog log)
    {
        _log = log;
    }

    public void Register(string method, Func<JsonElement, object?> handler) => _methods[method] = handler;

    /// <summary>处理一条来自仪表盘的消息；respond 负责把响应 JSON 回送给页面。</summary>
    public void Handle(string messageJson, Action<string> respond)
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

            if (!_methods.TryGetValue(method, out var handler))
            {
                respond(JsonSerializer.Serialize(new { id, error = $"宿主未实现方法：{method}" }));
                return;
            }

            var result = handler(parameters);
            respond(JsonSerializer.Serialize(new { id, payload = result }));
        }
        catch (Exception ex)
        {
            _log.Error("数据桥调用失败。", ex);
            respond(JsonSerializer.Serialize(new { id, error = ex.Message }));
        }
    }
}
