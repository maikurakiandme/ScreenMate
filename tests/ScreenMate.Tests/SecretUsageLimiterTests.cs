using ScreenMate.Core.Secrets;
using ScreenMate.Plugins;

namespace ScreenMate.Tests;

/// <summary>密钥请求限流（docs/design/15 §P0-2）。</summary>
public class SecretUsageLimiterTests
{
    [Fact]
    public void TryAcquire_AllowsUpToLimit()
    {
        var limiter = new SecretUsageLimiter(maxRequests: 3, window: TimeSpan.FromMinutes(10));
        var now = DateTimeOffset.UtcNow;

        Assert.True(limiter.TryAcquire("token-usage", "minimaxKey", now));
        Assert.True(limiter.TryAcquire("token-usage", "minimaxKey", now));
        Assert.True(limiter.TryAcquire("token-usage", "minimaxKey", now));
        Assert.False(limiter.TryAcquire("token-usage", "minimaxKey", now));
    }

    [Fact]
    public void TryAcquire_IsolatesPerSecret()
    {
        var limiter = new SecretUsageLimiter(maxRequests: 1, window: TimeSpan.FromMinutes(10));
        var now = DateTimeOffset.UtcNow;

        Assert.True(limiter.TryAcquire("token-usage", "minimaxKey", now));
        Assert.False(limiter.TryAcquire("token-usage", "minimaxKey", now));

        // 另一个密钥不受影响
        Assert.True(limiter.TryAcquire("token-usage", "mimoKey", now));

        // 另一个插件也不受影响
        Assert.True(limiter.TryAcquire("other-plugin", "minimaxKey", now));
    }

    [Fact]
    public void TryAcquire_AllowsAgainAfterWindow()
    {
        var limiter = new SecretUsageLimiter(maxRequests: 1, window: TimeSpan.FromMinutes(10));
        var start = DateTimeOffset.UtcNow;

        Assert.True(limiter.TryAcquire("token-usage", "minimaxKey", start));
        Assert.False(limiter.TryAcquire("token-usage", "minimaxKey", start.AddMinutes(5)));
        Assert.True(limiter.TryAcquire("token-usage", "minimaxKey", start.AddMinutes(11)));
    }

    [Fact]
    public void Reset_ClearsCounters()
    {
        var limiter = new SecretUsageLimiter(maxRequests: 1, window: TimeSpan.FromMinutes(10));
        var now = DateTimeOffset.UtcNow;

        Assert.True(limiter.TryAcquire("token-usage", "minimaxKey", now));
        Assert.False(limiter.TryAcquire("token-usage", "minimaxKey", now));

        limiter.Reset();

        Assert.True(limiter.TryAcquire("token-usage", "minimaxKey", now));
    }
}

/// <summary>密钥请求的 URL 准入规则（docs/design/15 §P0-2）。</summary>
public class PluginSecretPolicyTests
{
    private static PluginSecret Secret(params string[] prefixes) => new(
        "minimaxKey",
        "MiniMax Key",
        Array.Empty<PluginConsoleLink>(),
        null,
        new[] { "www.minimax.cn" },
        prefixes.Length == 0 ? null : prefixes);

    [Fact]
    public void IsUrlAllowed_WithPrefix_AllowsMatchingUrl()
    {
        var secret = Secret("https://www.minimax.cn/v1/token_plan/");

        Assert.True(PluginSecretPolicy.IsUrlAllowed(secret, "https://www.minimax.cn/v1/token_plan/remains", out _));
    }

    [Fact]
    public void IsUrlAllowed_WithPrefix_RejectsOtherPath()
    {
        var secret = Secret("https://www.minimax.cn/v1/token_plan/");

        Assert.False(PluginSecretPolicy.IsUrlAllowed(secret, "https://www.minimax.cn/v1/other", out var reason));
        Assert.Contains("允许前缀", reason);
    }

    [Fact]
    public void IsUrlAllowed_WithPrefix_RejectsOtherHost()
    {
        var secret = Secret("https://www.minimax.cn/v1/token_plan/");

        Assert.False(PluginSecretPolicy.IsUrlAllowed(secret, "https://evil.example/v1/token_plan/remains", out _));
    }

    [Fact]
    public void IsUrlAllowed_WithoutPrefix_FallsBackToHostList()
    {
        var secret = Secret();

        Assert.True(PluginSecretPolicy.IsUrlAllowed(secret, "https://www.minimax.cn/v1/anything", out _));
        Assert.False(PluginSecretPolicy.IsUrlAllowed(secret, "https://evil.example/v1/anything", out _));
    }

    [Fact]
    public void IsUrlAllowed_RejectsMalformedUrl()
    {
        Assert.False(PluginSecretPolicy.IsUrlAllowed(Secret(), "not-a-url", out _));
        Assert.False(PluginSecretPolicy.IsUrlAllowed(Secret(), string.Empty, out _));
    }

    [Fact]
    public void BuildAuthHeader_DefaultsToBearer()
    {
        var (name, value) = PluginSecretPolicy.BuildAuthHeader(Secret(), "sk-test");

        Assert.Equal("Authorization", name);
        Assert.Equal("Bearer sk-test", value);
    }

    [Fact]
    public void BuildAuthHeader_RespectsManifestOverrideWithoutPrefix()
    {
        var secret = new PluginSecret(
            "glmKey",
            "智谱 GLM Key",
            Array.Empty<PluginConsoleLink>(),
            null,
            new[] { "open.bigmodel.cn" },
            new[] { "https://open.bigmodel.cn/api/" },
            AuthHeader: "Authorization",
            AuthPrefix: string.Empty);

        var (name, value) = PluginSecretPolicy.BuildAuthHeader(secret, "raw-key");

        Assert.Equal("Authorization", name);
        Assert.Equal("raw-key", value);
        // 白名单边界不因自定义鉴权头放宽。
        Assert.True(PluginSecretPolicy.IsUrlAllowed(secret, "https://open.bigmodel.cn/api/monitor/usage/quota/limit", out _));
        Assert.False(PluginSecretPolicy.IsUrlAllowed(secret, "https://evil.example/api/monitor", out _));
    }

    [Fact]
    public void BuildAuthHeader_CustomHeaderWithPrefix()
    {
        var secret = new PluginSecret(
            "xKey",
            "X Key",
            Array.Empty<PluginConsoleLink>(),
            null,
            new[] { "api.example.com" },
            null,
            AuthHeader: "X-Api-Key",
            AuthPrefix: "Token ");

        var (name, value) = PluginSecretPolicy.BuildAuthHeader(secret, "abc");

        Assert.Equal("X-Api-Key", name);
        Assert.Equal("Token abc", value);
    }
}
