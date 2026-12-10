namespace ScreenMate.Core.Themes;

/// <summary>
/// 高对比度下，一个颜色 token 落到哪个**系统色角色**。
///
/// <para>为什么是「角色」而不是具体颜色：高对比度主题由用户在系统里选（每个主题的配色各不相同），
/// 程序不能写死任何颜色，只能声明「这个 token 在高对比度下应该跟随系统的哪一路颜色」。
/// 角色 → <c>SystemColors</c> 资源键的映射在 App 层（<c>Themes/HighContrastResources.cs</c>），
/// 这里保持无 UI 依赖、可单测（docs/design/40 §九）。</para>
/// </summary>
public enum HighContrastRole
{
    /// <summary>窗口底色（<c>SystemColors.Window</c>）。</summary>
    Window,

    /// <summary>窗口文字 / 描边（<c>SystemColors.WindowText</c>）。</summary>
    WindowText,

    /// <summary>控件面（<c>SystemColors.Control</c>）——悬停 / 按下 / 选中的中性底。</summary>
    Control,

    /// <summary>选中 / 强调填充（<c>SystemColors.Highlight</c>）。</summary>
    Highlight,

    /// <summary>强调填充之上的文字（<c>SystemColors.HighlightText</c>）。</summary>
    HighlightText,

    /// <summary>禁用态（<c>SystemColors.GrayText</c>）。</summary>
    GrayText,
}

/// <summary>
/// 高对比度映射表：颜色 token → 系统色角色。
///
/// <para><b>为什么需要它</b>：以前高对比度下只做到「不注入自己的强调色」，
/// 其余颜色仍是我们自己的 token —— 用户开了高对比度，界面照样是灰阶主题，
/// 等于把系统的无障碍设置当空气（docs/design/40 §九 记为「已知边界」）。</para>
///
/// <para><b>映射原则</b>（保守，宁可少用颜色）：
/// ① 所有表面都落到 <see cref="HighContrastRole.Window" /> —— 高对比度下靠**描边**分层，不靠明度差；
/// ② 悬停 / 按下 / 选中落到 <see cref="HighContrastRole.Highlight" />，**同时**把文字换成
///    <see cref="HighContrastRole.HighlightText" />（模板的悬停 / 选中触发器会一并换前景色）——
///    与 Windows 自己的菜单 / 列表一致；映射成 Control 时很多主题里 Control ≈ 背景，悬停会完全看不见（真机踩过）；
/// ③ 选中态另有「强调色竖条 / 勾选 / 开关轨道」这些**填充**落到 Highlight 来表达；
/// ④ 状态色（危险 / 成功 / 警告 / 信息）全部退成文字色 —— 高对比度下颜色不承载语义，语义靠文字；
/// ⑤ 副屏玻璃层与数据色同样退成系统色（副屏是 WebView，这一层只是让宿主 chrome 不冲突）。</para>
/// </summary>
public static class ThemeHighContrastMap
{
    /// <summary>token 名 → 系统色角色。</summary>
    public static IReadOnlyDictionary<string, HighContrastRole> Roles { get; } = new Dictionary<string, HighContrastRole>(StringComparer.Ordinal)
    {
        // ---- 表面：一律窗口底色（分层靠描边）----
        ["SurfaceBase"] = HighContrastRole.Window,
        ["SurfaceWindow"] = HighContrastRole.Window,
        ["SurfaceSecondary"] = HighContrastRole.Window,
        ["SurfaceTertiary"] = HighContrastRole.Window,
        ["SurfaceCard"] = HighContrastRole.Window,
        ["SurfaceCardHover"] = HighContrastRole.Control,
        ["SurfaceCardPressed"] = HighContrastRole.Control,
        ["SurfaceRaised"] = HighContrastRole.Window,
        ["SurfaceDisabled"] = HighContrastRole.Window,
        ["SurfaceOverlay"] = HighContrastRole.Window,

        // ---- 中性交互态：系统高亮色 + 高亮文字色（与 Windows 自己的菜单 / 列表一致）----
        // 真机踩过（2026-12-10）：映射成 Control 时，那个高对比度主题里 Control ≈ 背景 → 悬停完全看不见。
        // 文字色必须跟着换成 HighlightText（模板里悬停 / 选中触发器会一并换前景色）。
        ["SubtleHover"] = HighContrastRole.Highlight,
        ["SubtlePressed"] = HighContrastRole.Highlight,
        ["SubtleSelected"] = HighContrastRole.Highlight,
        ["SubtleHoverForeground"] = HighContrastRole.HighlightText,

        // ---- 插件徽标底板：静态元素，不该用高亮色（真机目检：满屏浅蓝）----
        ["BadgeFill"] = HighContrastRole.Control,

        // ---- 文本 ----
        ["TextPrimary"] = HighContrastRole.WindowText,
        ["TextSecondary"] = HighContrastRole.WindowText,
        ["TextTertiary"] = HighContrastRole.WindowText,
        ["TextDisabled"] = HighContrastRole.GrayText,
        ["TextOnBrand"] = HighContrastRole.HighlightText,

        // ---- 描边：高对比度下边框必须看得见 ----
        ["StrokeDefault"] = HighContrastRole.WindowText,
        ["StrokeHover"] = HighContrastRole.WindowText,
        ["StrokePressed"] = HighContrastRole.WindowText,
        ["StrokeDivider"] = HighContrastRole.WindowText,
        ["StrokeSubtle"] = HighContrastRole.WindowText,
        ["StrokeAccessible"] = HighContrastRole.WindowText,
        ["StrokeDisabled"] = HighContrastRole.GrayText,
        ["StrokeOnBrand"] = HighContrastRole.HighlightText,
        ["StrokeAlpha"] = HighContrastRole.WindowText,

        // ---- 滚动条滑块：高对比度下不透明（半透明叠在系统色上会糊）----
        ["ScrollThumbRest"] = HighContrastRole.WindowText,

        // ---- 浮层阴影：高对比度下不画自己的黑（系统色）----
        ["Shadow"] = HighContrastRole.WindowText,

        // ---- 强调：填充 = 系统选中色，填充之上 = 选中文字色 ----
        ["AccentBase"] = HighContrastRole.Highlight,
        ["AccentHover"] = HighContrastRole.Highlight,
        ["AccentPressed"] = HighContrastRole.Highlight,
        ["AccentSubtle"] = HighContrastRole.Control,
        ["AccentForeground"] = HighContrastRole.Highlight,
        ["OnAccent"] = HighContrastRole.HighlightText,
        ["FocusInner"] = HighContrastRole.WindowText,

        // ---- 状态色：退成文字色（语义靠文字，不靠颜色）----
        ["Danger"] = HighContrastRole.WindowText,
        ["DangerBg"] = HighContrastRole.Window,
        ["DangerBgStrong"] = HighContrastRole.Window,
        ["DangerBorder"] = HighContrastRole.WindowText,
        ["Success"] = HighContrastRole.WindowText,
        ["SuccessBg"] = HighContrastRole.Window,
        ["SuccessBgStrong"] = HighContrastRole.Window,
        ["SuccessBorder"] = HighContrastRole.WindowText,
        ["Warning"] = HighContrastRole.WindowText,
        ["WarningBg"] = HighContrastRole.Window,
        ["WarningBgStrong"] = HighContrastRole.Window,
        ["WarningBorder"] = HighContrastRole.WindowText,
        ["Info"] = HighContrastRole.WindowText,

        // ---- 副屏玻璃层 / 数据色（宿主 chrome 侧的一致性）----
        ["GlassFill"] = HighContrastRole.Window,
        ["GlassStroke"] = HighContrastRole.WindowText,
        ["GlassStrokeHover"] = HighContrastRole.WindowText,
        ["GlassHighlight"] = HighContrastRole.WindowText,
        ["DataCpu"] = HighContrastRole.WindowText,
        ["DataMem"] = HighContrastRole.WindowText,
        ["DataGpu"] = HighContrastRole.WindowText,
        ["DataHot"] = HighContrastRole.WindowText,
    };

    /// <summary>取某个 token 的系统色角色（没登记返回 null）。</summary>
    /// <param name="tokenName">颜色 token 名。</param>
    /// <returns>角色；未登记返回 null。</returns>
    public static HighContrastRole? RoleOf(string tokenName)
        => Roles.TryGetValue(tokenName, out var role) ? role : null;
}
