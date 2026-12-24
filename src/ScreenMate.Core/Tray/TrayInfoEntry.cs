namespace ScreenMate.Core.Tray;

/// <summary>
/// 托盘信息区的一条信息 = 一个指标 / 一个额度窗口 / 一行纯文本。
///
/// <para><b>为什么要「通用条目」而不是「额度行」</b>：托盘信息区是宿主的能力（docs/archive/25），
/// 插件只提供内容 —— 天气插件要显示「北京 26° 多云」、倒计时要显示「12:30」，
/// 都不该被迫伪装成「进度条 + 百分比」。没有 <see cref="Percent"/> 就是纯文本条目。</para>
///
/// <para>条目只描述「显示什么」，不描述「怎么排版」：列宽与对齐由宿主的 Grid 保证
/// （列宽 = 该列所有单元格的最大宽度 → 所有行严格对齐）。</para>
/// </summary>
/// <param name="Label">左侧标签（"5h" / "周" / "北京"）。</param>
/// <param name="Percent">进度 0..100；null = 不画进度条（纯文本条目）。</param>
/// <param name="Text">右侧文本（"17:14重置" / "26° 多云"）；null = 不显示。</param>
/// <param name="Low">低额度强调。判定由插件自己做。
/// ⚠️ 2026-12-24 起托盘文字**不渲染任何行尾标记**（用户要求任何情况下都不要 `⚠`）——
/// 字段保留在模型 / 桥协议里（数据不丢），但不参与排版。</param>
/// <param name="ElapsedPercent">周期时间进度 0..100（2026-12-24：托盘提示在条形里用 <c>|</c> 标时间进展）；
/// null = 不知道周期时长（到期 / 余额）→ 不画标记，不硬编造。</param>
public sealed record TrayInfoEntry(
    string Label,
    double? Percent = null,
    string? Text = null,
    bool Low = false,
    double? ElapsedPercent = null)
{
    /// <summary>标签为空时的占位（避免界面出现空白列）。</summary>
    public const string EmptyLabel = "—";

    /// <summary>规范化后的标签（空 → 占位符）。</summary>
    public string SafeLabel => string.IsNullOrWhiteSpace(Label) ? EmptyLabel : Label;

    /// <summary>进度是否要画成条（有百分比才画）。</summary>
    public bool HasBar => Percent is not null;

    /// <summary>是否有时间进度标记可画（有百分比 + 知道周期时间进度）。</summary>
    public bool HasTimeMarker => HasBar && ElapsedPercent is not null;
}
