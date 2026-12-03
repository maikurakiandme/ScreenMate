namespace ScreenMate.Core.Settings;

/// <summary>
/// 「设置改了哪些东西 → 需要做什么」的判定结果。
///
/// <para>为什么要有它：这类判定以前是 App 层里的内联比较
/// （<c>before.SecondaryScreenId != after.SecondaryScreenId</c>），
/// 而它成立的前提是「before 和 after 是两个不同的对象」——
/// 一旦调用方把**同一个对象**传进来（保存时直接改生效中的那份设置），
/// 比较就恒为 false，判定静默失效，症状是「换了副屏但接管没跟着换」
/// （真机 bug：2026-12-03 由 AGENTS.md 的「App 层不写可测逻辑」约束引出）。</para>
///
/// <para>现在这条规则是<strong>纯逻辑 + 有单测</strong>的：比较的两个对象来自不同来源，
/// 判定不再依赖「调用方传的是不是同一个引用」。</para>
/// </summary>
/// <param name="RequiresTakeoverRestart">
/// 选择的副屏变了 → 接管中的容器要迁到新副屏 → 需要重启接管。
/// </param>
public sealed record SettingsChangePlan(bool RequiresTakeoverRestart)
{
    /// <summary>什么都没变。</summary>
    public static SettingsChangePlan None { get; } = new(false);
}

/// <summary>设置变更判定（纯逻辑，可单测）。</summary>
public static class SettingsChangePlanner
{
    /// <summary>
    /// 比较保存前后的设置，算出需要执行的动作。
    /// </summary>
    /// <param name="before">保存前的设置（必须是<strong>未被改动</strong>的那一份）。</param>
    /// <param name="after">保存后的设置（草稿）。</param>
    public static SettingsChangePlan Compare(AppSettings before, AppSettings after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        // 副屏 id 用 OrdinalIgnoreCase 比较：Windows 的设备名不区分大小写（\\.\DISPLAY2）。
        var screenChanged = !string.Equals(
            before.SecondaryScreenId,
            after.SecondaryScreenId,
            StringComparison.OrdinalIgnoreCase);

        return new SettingsChangePlan(screenChanged);
    }
}
