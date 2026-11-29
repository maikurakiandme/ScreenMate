using ScreenMate.Core.Display;

namespace ScreenMate.Core.Takeover;

/// <summary>位图裁剪的执行结果。</summary>
public enum SeamClipResult
{
    /// <summary>已替换为裁剪变体并通过读回校验。</summary>
    Applied,

    /// <summary>无事可做（目标与当前一致）。</summary>
    Unchanged,

    /// <summary>当前形状裁不了（自定义光标 / 槽位对不上）→ 调用方按全墨迹内缩（局部退化为保守）。</summary>
    ShapeNotClippable,

    /// <summary>平台能力失败（读不到位图 / 替换或校验失败）→ 调用方整体退回保守模式。</summary>
    Failed,
}

/// <summary>
/// 接缝裁剪执行器：把**系统光标槽位**里的位图换成「接缝侧已裁透明」的变体。
///
/// <para><b>为什么裁位图而不是抢绘制</b>：硬件光标平面（MPO）画在哪应用管不了，
/// 但它画什么完全由系统光标位图决定；位图裁好，碎片在物理上不存在——
/// 不需要跟硬件平面赛跑（docs/design/21）。</para>
///
/// <para><b>实现约束</b>：
/// ① 全局光标资源替换是系统级状态 → 必须先有崩溃看门狗（<c>SPI_SETCURSORS</c> 恢复）；
/// ② <c>SetSystemCursor</c> 会销毁传入句柄、可能慢、可能不生效 → 每次替换后必须**读回校验**，
///    校验不过就退回保守模式，绝不出错或露出碎片；
/// ③ 替换到硬件平面有传播延迟 → <see cref="SafeDepth"/> 在传播窗口内按「可能还在画的那张图」取最大。</para>
/// </summary>
public interface ISeamClipper
{
    /// <summary>是否可用（读不到位图 / 看门狗拉不起来时为 false → 调用方退回保守模式）。</summary>
    bool IsSupported { get; }

    /// <summary>当前是否持有裁剪变体。</summary>
    bool IsClipping { get; }

    /// <summary>
    /// 正在被绘制的位图可能达到的墨迹（物理像素、含端点；含替换传播窗口内的旧图）。
    /// <see cref="CursorClipDepth.None"/> = 没在裁剪（原图，调用方按全墨迹内缩）。
    /// </summary>
    CursorClipDepth SafeDepth { get; }

    /// <summary>准备（UI 线程调用）：快照原始光标、拉起看门狗。失败置 <see cref="IsSupported"/> = false。</summary>
    void Prepare(int primaryDpi);

    /// <summary>把活跃光标槽位替换为目标深度的裁剪变体（目标全 -1 = 还原原图）。</summary>
    SeamClipResult TryApply(CursorClipDepth depth);

    /// <summary>还原所有被替换的槽位（离开接缝 / 退出接管 / 挂起时调用）。</summary>
    void Restore();
}

/// <summary>未钳制的原始鼠标位置（钩子实时记录，用来把裁剪对准用户真实意图）。</summary>
public interface IRawCursorPosition
{
    /// <summary>取最近一次鼠标事件的屏幕坐标；取不到（未装钩子 / 尚无事件）返回 false。</summary>
    bool TryGetRawPosition(out int x, out int y);

    /// <summary>最近是否有鼠标输入事件（区分「按住顶线」与「手离开鼠标」）。</summary>
    bool IsInputActive { get; }
}
