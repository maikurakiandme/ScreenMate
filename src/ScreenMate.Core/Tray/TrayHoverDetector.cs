namespace ScreenMate.Core.Tray;

/// <summary>托盘悬停判定结果。</summary>
public enum TrayHoverAction
{
    /// <summary>维持现状（不显示也不收起）。</summary>
    None,

    /// <summary>显示托盘信息区。</summary>
    Show,

    /// <summary>收起托盘信息区。</summary>
    Hide,
}

/// <summary>
/// 托盘信息区的悬停判定（纯逻辑，可单测）。
///
/// <para>为什么下沉到 Core：这段逻辑决定「浮窗什么时候出现、什么时候消失」，
/// 是用户最容易感知的部分；写在 App 层（WPF）就没有回归网。
/// App 层只负责取输入（光标位置 / 图标矩形 / 浮窗是否可见）再照着结论接线。</para>
///
/// <para>规则（与系统托盘气泡同节奏）：
/// <list type="bullet">
/// <item>光标停在图标上 <b>500ms</b> 才显示（鼠标扫过不弹）；</item>
/// <item>光标移到浮窗上 → 保持显示（可以看内容、可以点）；</item>
/// <item>光标离开图标和浮窗 → 立即收起。</item>
/// </list></para>
/// </summary>
public sealed class TrayHoverDetector
{
    /// <summary>光标开始停在托盘图标上的时刻（null = 没在图标上）。</summary>
    private DateTimeOffset? _hoverSince;

    /// <summary>清空悬停计时（模式切换 / 内容清空 / 菜单打开时用）。</summary>
    public void Reset() => _hoverSince = null;

    /// <summary>
    /// 判定这一轮应该做什么。
    /// </summary>
    /// <param name="overIcon">光标是否在托盘图标矩形内。</param>
    /// <param name="overPanel">光标是否在信息区浮窗内。</param>
    /// <param name="panelVisible">信息区当前是否可见。</param>
    /// <param name="now">当前时刻（可注入，便于单测）。</param>
    /// <param name="delay">悬停多久才显示。</param>
    public TrayHoverAction Evaluate(
        bool overIcon,
        bool overPanel,
        bool panelVisible,
        DateTimeOffset now,
        TimeSpan delay)
    {
        if (overIcon)
        {
            // 在图标上：开始计时；已经在显示就什么都不做。
            _hoverSince ??= now;

            if (panelVisible)
            {
                return TrayHoverAction.None;
            }

            return now - _hoverSince.Value >= delay ? TrayHoverAction.Show : TrayHoverAction.None;
        }

        // 不在图标上：鼠标在浮窗上 → 保持；否则收起并清计时。
        if (overPanel)
        {
            return TrayHoverAction.None;
        }

        _hoverSince = null;
        return panelVisible ? TrayHoverAction.Hide : TrayHoverAction.None;
    }
}
