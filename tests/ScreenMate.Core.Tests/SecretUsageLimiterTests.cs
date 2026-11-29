using ScreenMate.Core.Secrets;
using ScreenMate.Plugins;

namespace ScreenMate.Core.Tests;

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
}
