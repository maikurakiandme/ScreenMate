using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Display;

/// <summary>拓扑变化对账后要执行的动作（纯决策，副作用由 <see cref="TakeoverController" /> 执行）。</summary>
public sealed record TopologyChangePlan(
    /// <summary>副屏没了 → 无条件清理：撤容器、解锁光标、还原托管窗口、停守卫。
    /// 不管状态机接不接受事件都必须执行（2026-11-29 残留修复：以前事件被拒就什么都不清，
    /// 拔屏后容器被 Windows 搬到主屏就残留下来）。</summary>
    bool ForceCleanup,

    /// <summary>接管进行中拓扑变了（换主屏 / 换副屏 / 改分辨率）→ 无缝迁移接管上下文。</summary>
    bool Reconfigure,

    /// <summary>副屏出现/恢复（含启动即插着）→ 按记忆意图或强制开关自动接管。</summary>
    bool TryAutoEnter,

    /// <summary>给日志/托盘的一句话说明。</summary>
    string Reason);

/// <summary>
/// 拓扑变化对账计划器：比较「上次快照 vs 现在」+ 接管状态 + 自动接管策略，
/// 产出该做什么。纯函数，无副作用（docs/design/22-topology-change-and-auto-takeover.md）。
///
/// <para>覆盖的变化类型（一张表说清语义）：</para>
/// <list type="table">
///   <item><term>副屏拔掉</term><description>无条件清理（拔前接管中 → 降级，记忆意图保持）</description></item>
///   <item><term>副屏插上</term><description>记忆意图 = 想接管（或强制开关开）→ 自动接管；否则保持正常</description></item>
///   <item><term>主屏切换</term><description>接管中 → 无缝迁移到「新主屏 + 新副屏」；正常模式无需动作</description></item>
///   <item><term>副屏矩形/DPI 变</term><description>接管中 → 重定位容器 + 重算接缝；正常模式无需动作</description></item>
/// </list>
/// </summary>
public static class TopologyChangePlanner
{
    /// <summary>
    /// 算出这一次对账要做什么。
    /// </summary>
    /// <param name="before">上次对账时的快照；null = 启动后第一次对账。</param>
    /// <param name="after">现在的快照。</param>
    /// <param name="state">当前接管状态。</param>
    /// <param name="autoEnterAllowed">自动接管是否允许（记忆意图 = 想接管，或强制开关开）。</param>
    public static TopologyChangePlan Plan(
        TopologySnapshot? before,
        TopologySnapshot after,
        TakeoverState state,
        bool autoEnterAllowed)
    {
        var target = after.Target;

        // 1) 副屏没了（接管目标不可用）→ 无条件清理。这条永远优先，其余动作都建立在「屏幕还在」之上。
        if (target is null)
        {
            return new TopologyChangePlan(
                ForceCleanup: true,
                Reconfigure: false,
                TryAutoEnter: false,
                Reason: before?.Target is null ? "没有可用副屏（清理兜底）" : "副屏已断开，接管退出");
        }

        var appeared = before is null || before.Target is null;
        var changed = before is not null
                      && before.Target is not null
                      && !before.SameAs(after);

        // 2) 接管中拓扑变了 → 无缝迁移（换主屏 / 换副屏 / 改分辨率 / 换 DPI 都走这里）。
        if (state == TakeoverState.TakeoverActive && changed)
        {
            return new TopologyChangePlan(false, true, false, "显示器拓扑变化，接管迁移到新布局");
        }

        // 3) 降级态（拔掉过）副屏回来了 → 按意图恢复；意图不明则收场回正常模式。
        if (state == TakeoverState.TakeoverDegraded)
        {
            return new TopologyChangePlan(false, false, autoEnterAllowed,
                autoEnterAllowed ? "副屏已恢复，重新接管" : "副屏已恢复，但不自动接管，回到正常模式");
        }

        // 4) 正常模式 + 副屏出现（含启动时就插着）→ 按意图自动接管。
        //    「出现」而不是「任何变化」：正常模式下改分辨率不该把用户拽进接管。
        if (state == TakeoverState.Normal && appeared && autoEnterAllowed)
        {
            return new TopologyChangePlan(false, false, true,
                before is null ? "启动即检测到副屏，自动接管" : "副屏已连接，自动接管");
        }

        return new TopologyChangePlan(false, false, false, "拓扑变化无需处理");
    }
}
