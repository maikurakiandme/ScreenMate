namespace ScreenMate.Core.Secrets;

/// <summary>
/// 密钥请求限流：限制「同一个插件的同一个密钥」在时间窗口内的带密钥请求次数。
///
/// <para>为什么需要：插件身份在当前架构下不可验证（所有插件跑在同一个文档上下文里，
/// 见 docs/design/15 §4），冒用者可以用用户的 Key 反复请求厂商接口消耗额度。
/// 限流把「无限用」压成「有限用」，配合日志可以发现异常调用。</para>
/// </summary>
public sealed class SecretUsageLimiter
{
    /// <summary>默认窗口内的最大请求次数。</summary>
    public const int DefaultMaxRequests = 30;

    /// <summary>默认窗口长度（10 分钟）。</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(10);

    private readonly int _maxRequests;
    private readonly TimeSpan _window;
    private readonly Dictionary<string, Queue<DateTimeOffset>> _hits = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public SecretUsageLimiter(int maxRequests = DefaultMaxRequests, TimeSpan? window = null)
    {
        _maxRequests = Math.Max(1, maxRequests);
        _window = window ?? DefaultWindow;
    }

    /// <summary>
    /// 申请一次带密钥请求的配额；成功返回 true，超限返回 false。
    /// </summary>
    public bool TryAcquire(string pluginId, string secretKey, DateTimeOffset now)
    {
        var key = $"{pluginId}::{secretKey}";

        lock (_gate)
        {
            if (!_hits.TryGetValue(key, out var queue))
            {
                queue = new Queue<DateTimeOffset>();
                _hits[key] = queue;
            }

            // 丢掉窗口外的记录
            while (queue.Count > 0 && now - queue.Peek() > _window)
            {
                queue.Dequeue();
            }

            if (queue.Count >= _maxRequests)
            {
                return false;
            }

            queue.Enqueue(now);
            return true;
        }
    }

    /// <summary>清空计数（设置页「测试连接」之类的调试动作后可以调用）。</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _hits.Clear();
        }
    }
}
