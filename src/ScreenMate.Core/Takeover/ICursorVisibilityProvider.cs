namespace ScreenMate.Core.Takeover;

/// <summary>
/// 屏幕上「此刻有没有光标被画出来」的探测（由 App 层用 <c>GetCursorInfo</c> 实现）。
///
/// <para><b>为什么需要它</b>（docs/design/35）：接管模式里，光标裁剪矩形要按「会越过接缝的墨迹」
/// 内缩。以前这个墨迹取自**光标形状**，可形状还在 ≠ 光标还在 ——
/// 游戏 / Unity / 远程桌面这类「接管鼠标」的应用会**隐藏系统光标**、自己画十字，
/// 此时屏幕上**一个光标像素都没有**，却仍然被按形状墨迹内缩 →
/// 主屏接缝处凭空多出一条「一个鼠标宽」的死区（用户报的现象）。</para>
///
/// <para>反过来，**光标可见时**内缩必须照旧：硬件光标平面跨输出不裁剪（MPO），
/// 墨迹越过接缝就会在副屏上留下碎片（docs/design/21 / 06）。</para>
/// </summary>
public interface ICursorVisibilityProvider
{
    /// <summary>
    /// 屏幕上此刻是否有光标被绘制。
    /// false = 应用接管并隐藏了光标（此时没有任何墨迹会越过接缝）。
    /// 读不到状态时应返回 true（保守：宁可留死区也不漏碎片）。
    /// </summary>
    bool IsCursorVisible { get; }
}
