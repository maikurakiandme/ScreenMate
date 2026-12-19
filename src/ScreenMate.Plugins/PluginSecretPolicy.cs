namespace ScreenMate.Plugins;

/// <summary>
/// 密钥请求的准入规则（宿主强制，docs/design/15 §P0-2）。
///
/// <para>为什么收紧：插件身份在当前架构下不可验证，所有插件跑在同一个文档上下文里，
/// 冒用者可以自称成内置插件，让宿主用自己的 Key 替他发请求。
/// 把「允许的域名」收紧成「允许的 URL 前缀」后，能被冒用的面从「整站」缩到「明确的几个接口」。</para>
/// </summary>
public static class PluginSecretPolicy
{
    /// <summary>
    /// 按 manifest 声明拼出鉴权请求头（默认 <c>Authorization: Bearer &lt;key&gt;</c>；
    /// 声明了 <c>authHeader</c> / <c>authPrefix</c> 的按声明来，如智谱用量接口直接用原始 Key）。
    /// 宿主三处（设置页测试连接 / 托盘取数 / 桥 net.fetchSecret）共用这一份规则。
    /// </summary>
    public static (string HeaderName, string HeaderValue) BuildAuthHeader(PluginSecret secret, string secretValue)
        => (secret.EffectiveAuthHeader, secret.EffectiveAuthPrefix + (secretValue ?? string.Empty));

    /// <summary>
    /// 判断某个 URL 是否允许携带该密钥发起请求。
    /// </summary>
    /// <param name="secret">密钥声明（含域名白名单与可选的 URL 前缀白名单）。</param>
    /// <param name="url">插件请求的 URL。</param>
    /// <param name="reason">不通过时的原因（给插件看的人话）。</param>
    public static bool IsUrlAllowed(PluginSecret secret, string url, out string reason)
    {
        reason = string.Empty;

        if (string.IsNullOrWhiteSpace(url))
        {
            reason = "URL 为空。";
            return false;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            reason = "URL 不是绝对地址。";
            return false;
        }

        // 声明了前缀就按前缀判（更严格）。
        var prefixes = secret.EffectiveUrlPrefixes;
        if (prefixes.Count > 0)
        {
            if (prefixes.Any(prefix => url.Trim().StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            reason = $"URL 不在「{secret.Label}」的允许前缀内。";
            return false;
        }

        // 没声明前缀 → 回退到域名白名单（兼容旧插件）。
        if (secret.Hosts.Any(host => string.Equals(host, uri.Host, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        reason = $"域名不在「{secret.Label}」的允许列表里：{uri.Host}。";
        return false;
    }
}
