namespace ScreenMate.Core.Settings;

/// <summary>光标边界模式（settings.json 的 <c>cursorBoundaryMode</c>）。</summary>
public static class CursorBoundaryModes
{
    /// <summary>精确：光标能到屏幕最边缘（与单屏一致），副屏边缘可能出现光标碎片。</summary>
    public const string Exact = "exact";

    /// <summary>保守：裁剪矩形内缩，光标图像绝不越界，代价是屏幕边缘差一点够不到。</summary>
    public const string Conservative = "conservative";

    /// <summary>
    /// 智能（推荐）：把**系统光标位图**在接缝侧裁透明（接缝裁剪光标，docs/design/21）。
    /// 硬件光标平面无内容可画 → 副屏边缘不出现碎片，且热点仍能到屏幕最边缘
    /// （贴边时观感与单屏一致；没有相邻屏的角落段完全可达）。
    /// 位图替换在本机不生效时自动退化为保守模式（2026-11-29 真机验证通过）。
    /// </summary>
    public const string Smart = "smart";

    /// <summary>是否是保守模式（未知值一律当精确处理）。</summary>
    public static bool IsConservative(string? mode)
        => string.Equals(mode, Conservative, StringComparison.OrdinalIgnoreCase);

    /// <summary>是否是智能模式（接缝裁剪光标）。</summary>
    public static bool IsSmart(string? mode)
        => string.Equals(mode, Smart, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 自动（推荐）：按系统状态选策略。
    ///
    /// - 系统关着 MPO（光标由 DWM 合成，会被正确裁剪）→ 用「精确」：热点到边缘，完美；
    /// - 系统开着 MPO（硬件光标平面，跨屏会溢出）→ 用「智能」（接缝裁剪位图，真机验证通过）。
    /// </summary>
    public const string Auto = "auto";

    /// <summary>是否是自动模式（未设置 / 显式 auto 都算）。</summary>
    public static bool IsAuto(string? mode)
        => string.IsNullOrWhiteSpace(mode)
            || string.Equals(mode, Auto, StringComparison.OrdinalIgnoreCase);
}
