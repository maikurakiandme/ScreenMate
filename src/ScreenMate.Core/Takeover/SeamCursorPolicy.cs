namespace ScreenMate.Core.Takeover;

/// <summary>
/// 接缝内缩的可见性策略（纯逻辑）。
///
/// <para><b>核心命题</b>（docs/design/35）：</para>
/// <blockquote>
/// 位置内缩量 = **真正会被画到接缝另一侧的那部分墨迹宽度**
/// </blockquote>
///
/// <para>旧实现把「光标形状的墨迹」当成「会被画出来的墨迹」，于是：
/// 应用接管鼠标并**隐藏**系统光标时（游戏 / Unity / 远程桌面最常见），
/// 屏幕上根本没有光标，却仍被内缩一个鼠标宽度 → 主屏接缝处出现死区，
/// 而副屏又不可能漏（没东西可漏）→ **纯亏**。</para>
///
/// <para>修正后分三种情况：</para>
/// <list type="bullet">
/// <item><b>光标不可见</b> → 内缩 = 0 → 裁剪矩形 = 主屏完整矩形 → 死区消失，
///       接缝最后一列完全可达；副屏也不会漏（没有墨迹）。</item>
/// <item><b>光标可见且是我们裁过的变体</b> → 内缩 = 变体深度 + 余量（不变式照旧）。</item>
/// <item><b>光标可见但形状不可控</b>（应用自定义光标顶掉了我们的裁剪）→ 内缩 = 该形状真实墨迹
///       （物理下限，除非关掉 MPO 让 Windows 自己裁）。</item>
/// </list>
///
/// <para>另一条配套动作：光标不可见时**不还原**已装进系统槽位的裁剪变体 ——
/// 应用恢复显示光标时若用的是系统光标，显示的就是**我们裁过的版本** → 不会漏一帧碎片。</para>
/// </summary>
public static class SeamCursorPolicy
{
    /// <summary>零墨迹：没有任何东西会被画出来（光标被应用隐藏）。</summary>
    public static readonly CursorBoundary.Ink None = new(0, 0, 0, 0);

    /// <summary>
    /// 四个方向上的「虚拟缝」宽度（物理像素）：主屏与相邻显示器之间的空隙。
    /// 缝不属于任何显示器 → 不会被任何屏幕渲染 → **光标越界的部分落进缝里 = 看不见**。
    /// </summary>
    public readonly record struct SeamGaps(int Left, int Right, int Top, int Bottom)
    {
        /// <summary>没有缝（两块屏紧贴）。</summary>
        public static readonly SeamGaps None = new(0, 0, 0, 0);
    }

    /// <summary>
    /// 按「虚拟缝」宽度收窄位置内缩量。
    ///
    /// <para><b>为什么</b>（docs/design/34）：位置内缩量 = 光标墨迹宽，
    /// 这是为了「墨迹不越过接缝」。但若接缝处本来就有 <b>G</b> 像素的空洞
    /// （主屏与副屏在桌面上没挨着），那么越过接缝的墨迹会**落进空洞里** → 不会被渲染 →
    /// 根本不需要拦它 → 内缩量可以缩到 <c>max(0, 墨迹 − G)</c>。</para>
    ///
    /// <para>结果：<b>死区与漏出同时消失</b>（漏出落在空洞里，看不见）——
    /// 这是不动系统的前提下唯一能两全的办法（空洞由用户在显示设置里拖出来）。</para>
    /// </summary>
    /// <param name="ink">原本要内缩的墨迹。</param>
    /// <param name="gaps">各方向的空洞宽度。</param>
    public static CursorBoundary.Ink ApplyGap(CursorBoundary.Ink ink, SeamGaps gaps)
    {
        static int Shrink(int value, int gap) => gap <= 0 ? value : Math.Max(0, value - gap);

        return new CursorBoundary.Ink(
            Shrink(ink.Left, gaps.Left),
            Shrink(ink.Right, gaps.Right),
            Shrink(ink.Up, gaps.Top),
            Shrink(ink.Down, gaps.Bottom));
    }

    /// <param name="cursorVisible">屏幕上此刻是否有光标被绘制。</param>
    /// <param name="drawnInk">若光标可见，本来会被画出来的墨迹（物理像素、含端点）。</param>
    public static CursorBoundary.Ink PositionInk(bool cursorVisible, CursorBoundary.Ink drawnInk)
        => cursorVisible ? drawnInk : None;


    /// <summary>
    /// 光标不可见时是否保持已装的裁剪变体待命（不还原）。
    /// </summary>
    /// <param name="cursorVisible">屏幕上此刻是否有光标被绘制。</param>
    /// <param name="engaged">是否在接缝带内（带外当然要还原，别让系统槽位一直挂着裁剪变体）。</param>
    public static bool KeepInstalledVariant(bool cursorVisible, bool engaged)
        => !cursorVisible && engaged;
}
