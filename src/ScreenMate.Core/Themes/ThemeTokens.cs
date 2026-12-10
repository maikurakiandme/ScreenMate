namespace ScreenMate.Core.Themes;

/// <summary>主题变体（浅色 / 深色）。</summary>
public enum ThemeVariant
{
    /// <summary>浅色。</summary>
    Light,

    /// <summary>深色。</summary>
    Dark,
}

/// <summary>
/// 颜色 token（一个名字，两套取值）。
/// </summary>
/// <param name="Name">token 名（PascalCase；CSS 变量名与 XAML 资源键由它派生）。</param>
/// <param name="Light">浅色取值。</param>
/// <param name="Dark">深色取值。</param>
/// <param name="Usage">用途说明（人读，不参与逻辑）。</param>
public sealed record ThemeColorToken(string Name, ThemeColor Light, ThemeColor Dark, string Usage);

/// <summary>
/// 数值 token（尺寸 / 间距 / 字号 / 行高 / 时长）。
/// </summary>
/// <param name="Name">token 名。</param>
/// <param name="Value">数值。</param>
/// <param name="Unit">单位（<c>px</c> / <c>ms</c> / 无）。</param>
/// <param name="Usage">用途说明。</param>
public sealed record ThemeNumberToken(string Name, double Value, string Unit, string Usage);

/// <summary>
/// 文本 token（字体族 / 缓动曲线）。
/// </summary>
/// <param name="Name">token 名。</param>
/// <param name="Value">字面量。</param>
/// <param name="Usage">用途说明。</param>
public sealed record ThemeTextToken(string Name, string Value, string Usage);

/// <summary>
/// 设计 token 表（单一来源）。
///
/// <para>规格见 <c>docs/design/38-fluent-visual-language.md</c>：
/// 颜色取 Fluent 2 的**语义层**（不是照抄某一版的具体色值），
/// 尺寸 / 间距 / 字阶按 Fluent 2 的节奏收敛到本项目实际用到的档位。</para>
///
/// <para><b>规则</b>：token 只有这一份定义。CSS（<c>src/frontend/css/tokens.css</c>）
/// 与 XAML（<c>src/ScreenMate.App/Themes/*.xaml</c>）是它的**产物**，
/// 由 <c>ThemeArtifactTests</c> 断言三者一致 —— 改了这里忘了改产物，测试会红。</para>
/// </summary>
public static class ThemeTokens
{
    /// <summary>默认强调色（浅色变体）——系统没给出强调色时的兜底。</summary>
    public static readonly ThemeColor AccentLightDefault = ThemeColor.Parse("#0F6CBD");

    /// <summary>默认强调色（深色变体）。</summary>
    public static readonly ThemeColor AccentDarkDefault = ThemeColor.Parse("#479EF5");

    /// <summary>颜色 token 表。</summary>
    public static IReadOnlyList<ThemeColorToken> Colors { get; } =
    [
        new("SurfaceBase", Parse("#FAFAFA"), Parse("#202020"), "窗口底 / 侧栏底"),
        new("SurfaceWindow", Parse("#FAFAFA"), Parse("#202020"), "窗口表面（材质生效时运行时改成半透明，让 Mica 透出来；否则等同 SurfaceBase）"),
        new("SubtleHover", Parse("#F5F5F5"), Parse("#383838"), "中性悬停底（列表项 / 导航项 / 菜单项）"),
        new("SubtleSelected", Parse("#EBEBEB"), Parse("#333333"), "中性选中底（列表项 / 导航项 / 分段控件）"),
        new("SurfaceSecondary", Parse("#F3F3F3"), Parse("#272727"), "内容区分层"),
        new("SurfaceTertiary", Parse("#EEEEEE"), Parse("#2C2C2C"), "输入框 / 分组块"),
        new("SurfaceCard", Parse("#FFFFFF"), Parse("#2B2B2B"), "卡片 / 面板"),
        new("SurfaceRaised", Parse("#FFFFFF"), Parse("#323232"), "浮层（菜单 / 对话框）"),
        new("TextPrimary", Parse("#242424"), Parse("#FFFFFF"), "主文本"),
        new("TextSecondary", Parse("#616161"), Parse("#D6D6D6"), "次要说明"),
        new("TextTertiary", Parse("#6A6A6A"), Parse("#ADADAD"), "弱提示 / 占位"),
        new("TextDisabled", Parse("#B0B0B0"), Parse("#6E6E6E"), "禁用态（WCAG 豁免）"),
        new("StrokeDefault", Parse("#D6D6D6"), Parse("#525252"), "控件边框"),
        new("StrokeControl", Parse("#C8C8C8"), Parse("#6B6B6B"), "输入框 / 按钮边框"),
        new("StrokeDivider", Parse("#E5E5E5"), Parse("#3B3B3B"), "分隔线"),
        new("AccentBase", AccentLightDefault, AccentDarkDefault, "强调色（运行时被系统强调色覆盖）"),
        new("AccentHover", Parse("#115EA3"), Parse("#62ABF5"), "强调色悬停态"),
        new("AccentPressed", Parse("#0C3B5E"), Parse("#2886DE"), "强调色按下态"),
        new("AccentSubtle", Parse("#EFF6FC"), Parse("#132C47"), "强调色弱背景（选中项）"),
        new("OnAccent", Parse("#FFFFFF"), Parse("#000000"), "强调色之上的文字"),
        new("Danger", Parse("#C42B1C"), Parse("#FF99A4"), "错误 / 危险"),
        new("Warning", Parse("#9D5D00"), Parse("#FCE100"), "警告"),
        new("Success", Parse("#0F7B0F"), Parse("#6CCB5F"), "成功"),
        new("Info", Parse("#0078D4"), Parse("#54B6E2"), "信息"),
        new("GlassFill", Parse("#B8FFFFFF"), Parse("#B81A1A1A"), "副屏卡片玻璃层（半透明深色，压在壁纸上）"),
        new("GlassStroke", Parse("#4DFFFFFF"), Parse("#33FFFFFF"), "玻璃层描边"),
        new("GlassHighlight", Parse("#1FFFFFFF"), Parse("#14FFFFFF"), "玻璃层顶部高光"),
    ];

    /// <summary>数值 token 表。</summary>
    public static IReadOnlyList<ThemeNumberToken> Numbers { get; } =
    [
        new("RadiusSm", 2, "px", "圆角：小（标签 / 徽标）"),
        new("RadiusMd", 4, "px", "圆角：中（控件默认）"),
        new("RadiusLg", 8, "px", "圆角：大（面板）"),
        new("RadiusCard", 12, "px", "圆角：副屏卡片（沿用现状，比 Fluent 的 8 略大）"),
        new("Space1", 4, "px", "间距 1"),
        new("Space2", 8, "px", "间距 2"),
        new("Space3", 12, "px", "间距 3"),
        new("Space4", 16, "px", "间距 4"),
        new("Space5", 20, "px", "间距 5"),
        new("Space6", 24, "px", "间距 6"),
        new("Space7", 32, "px", "间距 7"),
        new("FontSizeCaption2", 10, "px", "字阶 Caption2"),
        new("FontSizeCaption1", 12, "px", "字阶 Caption1"),
        new("FontSizeBody2", 12, "px", "字阶 Body2"),
        new("FontSizeBody1", 14, "px", "字阶 Body1（默认）"),
        new("FontSizeSubtitle2", 16, "px", "字阶 Subtitle2"),
        new("FontSizeSubtitle1", 20, "px", "字阶 Subtitle1"),
        new("FontSizeTitle3", 20, "px", "字阶 Title3"),
        new("FontSizeTitle2", 24, "px", "字阶 Title2"),
        new("LineHeightCaption2", 14, "px", "行高 Caption2"),
        new("LineHeightCaption1", 16, "px", "行高 Caption1"),
        new("LineHeightBody2", 16, "px", "行高 Body2"),
        new("LineHeightBody1", 20, "px", "行高 Body1"),
        new("LineHeightSubtitle2", 22, "px", "行高 Subtitle2"),
        new("LineHeightSubtitle1", 28, "px", "行高 Subtitle1"),
        new("LineHeightTitle3", 28, "px", "行高 Title3"),
        new("LineHeightTitle2", 32, "px", "行高 Title2"),
        new("FontWeightSemiBold", 600, "", "半粗字重"),
        new("ControlHeight", 32, "px", "控件标准高度（按钮 / 输入框 / 下拉）"),
        new("NavItemHeight", 36, "px", "设置窗口导航项高度"),
        new("NavPaneWidth", 248, "px", "设置窗口导航栏宽度"),
        new("ContentMaxWidth", 1000, "px", "设置页内容列最大宽度（官方建议 1000–1100）"),
        new("IconSize", 16, "px", "导航图标字号"),
        new("InputWidth", 260, "px", "输入框 / 下拉框标准宽度"),
        new("InputWidthNarrow", 160, "px", "短输入宽度（按键名 / 数量 / 间隔）"),
        new("DurationFast", 100, "ms", "动效：快（悬停反馈）"),
        new("DurationNormal", 200, "ms", "动效：常规"),
        new("DurationSlow", 300, "ms", "动效：慢（页面切换）"),
        new("FocusStrokeWidth", 1, "px", "焦点环粗细"),
    ];

    /// <summary>文本 token 表。</summary>
    public static IReadOnlyList<ThemeTextToken> Texts { get; } =
    [
        new("FontFamilyText", "Segoe UI Variable Text, Segoe UI, Microsoft YaHei, sans-serif", "正文字体族"),
        new("FontFamilyDisplay", "Segoe UI Variable Display, Segoe UI, Microsoft YaHei, sans-serif", "标题字体族"),
        new("FontFamilyIcon", "Segoe Fluent Icons, Segoe MDL2 Assets", "图标字体族（Win11 用 Fluent Icons，Win10 回退 MDL2）"),
        new("EasingStandard", "cubic-bezier(0.33, 0, 0.67, 1)", "标准缓动曲线"),
        new("Shadow4", "0 1px 2px rgba(0, 0, 0, 0.14)", "阴影：卡片（贴地一层）"),
        new("Shadow8", "0 2px 4px rgba(0, 0, 0, 0.16)", "阴影：悬浮按钮 / 工具条"),
        new("Shadow16", "0 4px 8px rgba(0, 0, 0, 0.18)", "阴影：弹出层（下拉 / 菜单）"),
        new("Shadow28", "0 8px 16px rgba(0, 0, 0, 0.22)", "阴影：对话框"),
    ];

    /// <summary>取颜色 token（找不到返回 null）。</summary>
    /// <param name="name">token 名。</param>
    /// <returns>token 或 null。</returns>
    public static ThemeColorToken? FindColor(string name)
        => Colors.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.Ordinal));

    /// <summary>取某变体下的颜色值（找不到 token 或名字不对返回 null）。</summary>
    /// <param name="name">token 名。</param>
    /// <param name="variant">变体。</param>
    /// <returns>颜色或 null。</returns>
    public static ThemeColor? ColorOf(string name, ThemeVariant variant)
    {
        var token = FindColor(name);
        if (token is null)
        {
            return null;
        }

        return variant == ThemeVariant.Light ? token.Light : token.Dark;
    }

    private static ThemeColor Parse(string hex) => ThemeColor.Parse(hex);
}
