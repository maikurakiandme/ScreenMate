namespace ScreenMate.Core.Takeover;

/// <summary>
/// 自动接管策略：「记忆态 + 可选强制」（2026-11-29 用户确认的语义）。
///
/// <list type="bullet">
///   <item><b>记忆意图</b>（<c>settings.json</c> 的 <c>LastTakeoverIntent</c>，跨重启）：
///     进入接管记 true，用户手动退出 / 紧急恢复记 false，被动拔屏<b>保持原值</b>。
///     于是「拔掉前是接管态 → 插回自动接管；手动退出过 → 插回不接管」。</item>
///   <item><b>强制开关</b>（<c>AutoTakeoverOnConnect</c>）：开了则插上副屏总是接管，覆盖记忆意图。</item>
/// </list>
///
/// 持久化与取值由调用方注入（Core 不碰文件），因此可单测。
/// </summary>
public sealed class TakeoverAutoPolicy
{
    private readonly Func<bool> _getIntent;
    private readonly Action<bool> _setIntent;
    private readonly Func<bool> _alwaysAuto;

    public TakeoverAutoPolicy(Func<bool> getIntent, Action<bool> setIntent, Func<bool> alwaysAuto)
    {
        _getIntent = getIntent ?? throw new ArgumentNullException(nameof(getIntent));
        _setIntent = setIntent ?? throw new ArgumentNullException(nameof(setIntent));
        _alwaysAuto = alwaysAuto ?? throw new ArgumentNullException(nameof(alwaysAuto));
    }

    /// <summary>什么都不记、也不自动接管的策略（默认；老调用方与测试用）。</summary>
    public static TakeoverAutoPolicy Disabled { get; } = new(() => false, _ => { }, () => false);

    /// <summary>插上副屏时是否允许自动接管（记忆意图 = 想接管，或强制开关开）。</summary>
    public bool ShouldAutoEnter => _alwaysAuto() || _getIntent();

    /// <summary>接管成功进入（手动或自动）→ 记住「想接管」。</summary>
    public void RememberEntered() => _setIntent(true);

    /// <summary>用户主动退出（托盘切换 / 紧急恢复）→ 记住「不想接管」。</summary>
    public void RememberUserExit() => _setIntent(false);
}
