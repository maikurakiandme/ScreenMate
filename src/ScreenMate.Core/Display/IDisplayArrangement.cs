namespace ScreenMate.Core.Display;

/// <summary>
/// 显示布局编排（抽象出来便于单测与 dev-sim 复用）。
///
/// <para><b>要解决的问题</b>（docs/design/37）：硬件光标平面按输出矩形绘制 →
/// 主屏贴边时越过接缝的墨迹会被**副屏**画出来（异缩放下就是「放大的鼠标」）。
/// 应用层只有「钳住热点（死区）」和「裁系统光标位图（应用一 <c>SetCursor</c> 就失效）」两个杠杆 →
/// 游戏用私有光标时永远是死区（文明 6 实测 48 物理像素）。</para>
///
/// <para><b>第三条路</b>：接管模式下副屏只显示我们的仪表盘，**它在虚拟桌面上的位置没人看得见** →
/// 把副屏挪到与主屏**不共享任何一条边**的位置 → 主屏四条边的外侧都不属于任何显示器 →
/// 越界的墨迹没有屏幕可画 → 碎片物理上不存在，且**不需要任何位置内缩**（死区为零）。
/// 这个结论**与应用是否接管鼠标、用什么光标完全无关**。</para>
///
/// <para><b>实现必须满足的安全性质</b>：应用时**不写数据库**（临时配置 → 重启即恢复用户原布局），
/// 应用前先落一份字节级还原记录，进程崩了也能还原。</para>
/// </summary>
public interface IDisplayArrangement
{
    /// <summary>当前是否处于「无接缝」布局（已应用且尚未还原）。</summary>
    bool IsApplied { get; }

    /// <summary>
    /// 把副屏挪到与主屏不共享任何一条边的位置。
    /// </summary>
    /// <param name="primary">主屏矩形。</param>
    /// <param name="secondaryId">副屏 id（写日志用）。</param>
    /// <param name="secondaryRect">副屏当前矩形。</param>
    /// <param name="applied">应用后系统**实际**给出的矩形（Windows 可能微调，例如把缝吸掉）。</param>
    /// <returns>是否成功（失败时调用方继续用现有的接缝防护，不影响接管）。</returns>
    bool TryApplySeamFree(
        ScreenRect primary,
        string secondaryId,
        ScreenRect secondaryRect,
        out ScreenRect applied);

    /// <summary>还原用户原本的显示布局（幂等）。</summary>
    void Restore();
}

/// <summary>不做事实现（单测 / dev-sim / 未启用时用）。</summary>
public sealed class NullDisplayArrangement : IDisplayArrangement
{
    public static readonly NullDisplayArrangement Instance = new();

    public bool IsApplied => false;

    public bool TryApplySeamFree(
        ScreenRect primary,
        string secondaryId,
        ScreenRect secondaryRect,
        out ScreenRect applied)
    {
        applied = secondaryRect;
        return false;
    }

    public void Restore()
    {
    }
}
