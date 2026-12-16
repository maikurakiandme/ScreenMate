using System.Net;

namespace ScreenMate.Core.Net;

/// <summary>一个已配置的系统代理端点（host + port）。</summary>
public readonly record struct ProxyEndpoint(string Host, int Port)
{
    /// <summary>端点是否一致（大小写不敏感；localhost / 127.0.0.1 / ::1 视为同一台本机）。</summary>
    public bool Matches(string host, int port)
        => Port == port && HostsEqual(Host, host);

    internal static bool HostsEqual(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IsLoopbackAlias(a) && IsLoopbackAlias(b);
    }

    private static bool IsLoopbackAlias(string host)
    {
        var normalized = host.Trim().Trim('[', ']').ToLowerInvariant();
        return normalized is "localhost" or "127.0.0.1" or "::1";
    }
}

/// <summary>
/// 系统代理端点识别（纯逻辑，有单测）。
///
/// <para><b>为什么需要它</b>：<see cref="NetProxy.CreateHardenedClient" /> 的 <c>ConnectCallback</c>
/// 只看得到「要连接的端点」。请求走系统代理时代理连接的目标是**代理本身**——本机代理
/// （Clash / v2rayN 等）就是 <c>127.0.0.1:端口</c>——如果把它当「请求目标解析到内网」拒绝，
/// 所有走本地代理的机器上网全灭（2026-12-16 真机踩过：插件全部「无法连接到 127.0.0.1:7897」）。</para>
///
/// <para><b>边界不变</b>：内网拦截只针对**请求目标**，代理跳板按「URL 主机名判定 + 代理自身策略」兜底
/// （与 <see cref="NetProxy" /> 类注释一致）；识别不出来的端点仍按严格口径拒绝。</para>
/// </summary>
public static class ProxyEndpoints
{
    /// <summary>代理探针 URL 的假主机（只用来问 IWebProxy「这类请求走不走代理、走哪个」）。</summary>
    private const string ProbeHost = "screenmate-proxy-probe.invalid";

    /// <summary>当前生效的代理端点（http / https 各问一次；直连或没有代理时为空）。</summary>
    public static IReadOnlyList<ProxyEndpoint> Resolve(IWebProxy? proxy)
    {
        if (proxy is null)
        {
            return Array.Empty<ProxyEndpoint>();
        }

        var found = new List<ProxyEndpoint>();
        foreach (var scheme in new[] { "http", "https" })
        {
            var probe = new Uri($"{scheme}://{ProbeHost}/");
            Uri? target;
            try
            {
                if (proxy.IsBypassed(probe))
                {
                    continue;
                }

                target = proxy.GetProxy(probe);
            }
            catch (Exception)
            {
                // PAC 脚本可能抛错：拿不到代理信息就按严格口径（什么都不放行）。
                continue;
            }

            if (target is null || string.Equals(target.Host, ProbeHost, StringComparison.OrdinalIgnoreCase))
            {
                continue; // GetProxy 返回原地址 = 直连
            }

            var endpoint = new ProxyEndpoint(target.Host, target.Port);
            if (!found.Any(e => e.Matches(endpoint.Host, endpoint.Port)))
            {
                found.Add(endpoint);
            }
        }

        return found;
    }

    /// <summary>给定端点是不是当前配置的代理（= 连接目标是代理跳板，不是请求目标本身）。</summary>
    public static bool IsConfiguredProxy(IWebProxy? proxy, string host, int port)
        => Resolve(proxy).Any(e => e.Matches(host, port));
}
