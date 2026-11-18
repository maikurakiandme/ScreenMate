namespace ScreenMate.Core.Display;

/// <summary>
/// 副屏选择器：决定「接管哪一块副屏」。
/// 业务代码只问 Current，不自己遍历副屏列表。
/// </summary>
public interface ISecondaryScreenProvider
{
    /// <summary>当前应当接管的副屏；null = 没有可用副屏。</summary>
    DisplayInfo? Current { get; }
}

/// <summary>
/// 基于拓扑 + 用户首选 id 的副屏选择器。
/// 规则（见 docs/design/09-multi-display-and-hosted-app.md）：
/// - 首选 id 命中某块副屏 → 用它；
/// - 首选为空或不命中（屏被拔了 / id 变了）→ 回退到第一块副屏，并触发 Fallback 供上层提示。
/// </summary>
public sealed class SecondaryScreenProvider : ISecondaryScreenProvider
{
    private readonly IDisplayTopology _topology;
    private string? _preferredId;

    public SecondaryScreenProvider(IDisplayTopology topology)
    {
        _topology = topology ?? throw new ArgumentNullException(nameof(topology));
    }

    /// <summary>首选副屏 id（用户选择；空 = 自动取第一块）。</summary>
    public string? PreferredId
    {
        get => _preferredId;
        set => _preferredId = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>首选 id 不存在、已回退到别的副屏时触发（参数 = 实际使用的副屏）。</summary>
    public event EventHandler<DisplayInfo>? Fallback;

    public DisplayInfo? Current
    {
        get
        {
            var secondaries = _topology.SecondaryScreens;
            if (secondaries.Count == 0)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(_preferredId))
            {
                var match = secondaries.FirstOrDefault(s => string.Equals(s.Id, _preferredId, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    return match;
                }

                // 首选的屏不在了（被拔掉 / id 变了）→ 回退并告知上层。
                var fallback = secondaries[0];
                Fallback?.Invoke(this, fallback);
                return fallback;
            }

            return secondaries[0];
        }
    }
}
