using System.Text.Json;

namespace ScreenMate.Core.Secrets;

/// <summary>
/// 密钥「测试连接」的结论翻译：把 HTTP 结果 + 厂商业务错误码翻译成一句用户看得懂的话。
///
/// <para>纯逻辑（不碰网络、不碰 WPF），所以能被单测覆盖——这块必须能测：
/// 真机上踩过的坑是「只看 HTTP 状态码」，MiniMax 对无效 Key 返回
/// <b>HTTP 200 + <c>base_resp.status_code=1004</c></b>，只认状态码会把假 Key 判成「测试通过」
/// （见 docs/design/12）。</para>
/// </summary>
public static class SecretProbe
{
    /// <summary>
    /// 从响应体里找业务层错误（HTTP 200 但其实失败）。识别不了返回 null（按 HTTP 状态判定）。
    /// MiniMax：<c>{"base_resp":{"status_code":1004,...}}</c>；MiMo：<c>{"error":{"message":"..."}}</c>。
    /// </summary>
    public static string? ReadBusinessError(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            if (root.TryGetProperty("base_resp", out var baseResp)
                && baseResp.TryGetProperty("status_code", out var code)
                && code.ValueKind == JsonValueKind.Number
                && code.GetInt32() != 0)
            {
                var message = baseResp.TryGetProperty("status_msg", out var msg)
                    ? msg.GetString()
                    : null;
                return string.IsNullOrWhiteSpace(message) ? $"status_code={code.GetInt32()}" : message;
            }

            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                var message = error.TryGetProperty("message", out var em) ? em.GetString() : null;
                if (!string.IsNullOrWhiteSpace(message))
                {
                    return message;
                }
            }

            if (root.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.False)
            {
                var message = root.TryGetProperty("message", out var sm)
                    ? sm.GetString()
                    : root.TryGetProperty("msg", out var msg2) ? msg2.GetString() : null;
                return string.IsNullOrWhiteSpace(message) ? "服务端返回失败。" : message;
            }

            return null;
        }
        catch (JsonException)
        {
            // 不是 JSON：无法判定，不阻断测试。
            return null;
        }
    }

    /// <summary>
    /// 把探测结果翻译成结论文案。
    /// </summary>
    /// <param name="ok">HTTP 层是否成功（2xx）。</param>
    /// <param name="status">HTTP 状态码（失败时可能是 0，表示连不上）。</param>
    /// <param name="transportError">传输层错误（超时、DNS、连接被拒…）；成功时为 null。</param>
    /// <param name="body">响应体（用于找业务错误码）。</param>
    public static string Describe(bool ok, int status, string? transportError, string? body)
    {
        if (ok)
        {
            var businessError = ReadBusinessError(body);
            return businessError is null
                ? "测试通过：服务端已接受这个 Key。"
                : "Key 无效或与区域不匹配：" + businessError;
        }

        return status switch
        {
            401 or 403 => "Key 无效或与地区不匹配（检查 Key 和区域设置）。",
            404 => "接口地址不存在（该厂商可能改了地址）。",
            _ => $"测试失败：HTTP {status} {transportError}".TrimEnd(),
        };
    }
}
