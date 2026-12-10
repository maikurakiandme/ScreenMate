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
/// <param name="Alias">对应的 Fluent 2 官方 alias token 名（<c>colorNeutralBackground1</c> 这种）；
/// 扩展 token 写「扩展」并在 <see cref="ThemeTokens.Extensions" /> 里登记理由。</param>
public sealed record ThemeColorToken(string Name, ThemeColor Light, ThemeColor Dark, string Usage, string Alias);

/// <summary>
/// 数值 token（尺寸 / 间距 / 字号 / 行高 / 时长）。
/// </summary>
/// <param name="Name">token 名。</param>
/// <param name="Value">数值。</param>
/// <param name="Unit">单位（<c>px</c> / <c>ms</c> / 无）。</param>
/// <param name="Usage">用途说明。</param>
/// <param name="Alias">对应的 Fluent 2 官方 global token 名（<c>size160</c> / <c>borderRadiusMedium</c> / <c>durationNormal</c>）。</param>
public sealed record ThemeNumberToken(string Name, double Value, string Unit, string Usage, string Alias);

/// <summary>
/// 文本 token（字体族 / 缓动曲线 / 阴影）。
/// </summary>
/// <param name="Name">token 名。</param>
/// <param name="Value">字面量。</param>
/// <param name="Usage">用途说明。</param>
/// <param name="Alias">对应的 Fluent 2 官方 global token 名（<c>curveEasyEase</c> / <c>shadow16</c>）。</param>
public sealed record ThemeTextToken(string Name, string Value, string Usage, string Alias);

/// <summary>
/// 设计 token 表（单一来源）。
///
/// <para>规格见 <c>docs/design/40-fluent-design-standard.md</c>：
/// ① 取值**一律引用 <see cref="ThemeRamps" />**（官方 global token），本文件里不写十六进制；
/// ② 语义对齐 Fluent 2 的 **alias token**（每个 token 的 <c>Alias</c> 字段写明官方名）；
/// ③ 确需扩展的（副屏玻璃层、副屏数据色板）逐条登记在 <see cref="Extensions" />，不登记不准加。</para>
///
/// <para><b>规则</b>：token 只有这一份定义。CSS（<c>src/frontend/css/tokens.css</c>）
/// 与 XAML（<c>src/ScreenMate.App/Themes/*.xaml</c>）是它的**产物**，
/// 由 <c>tools/theme-gen</c> 生成、<c>ThemeArtifactTests</c> 断言一致 —— 改了源头忘了重跑生成器，测试会红。</para>
/// </summary>
public static class ThemeTokens
{
    /// <summary>默认强调色（浅色变体）——系统没给出强调色时的兜底（= <c>Global.Color.Brand.80</c>）。</summary>
    public static readonly ThemeColor AccentLightDefault = ThemeRamps.Brand(80);

    /// <summary>默认强调色（深色变体）（= <c>Global.Color.Brand.70</c>）。</summary>
    public static readonly ThemeColor AccentDarkDefault = ThemeRamps.Brand(70);

    /// <summary>副屏玻璃层的填充（**扩展 token**，理由见 <see cref="Extensions" />）。</summary>
    public static readonly ThemeColor GlassFillValue = new(26, 26, 26, 230);

    /// <summary>玻璃层压在**纯白**壁纸上时的等效底色（可读性的最坏情况）。</summary>
    public static ThemeColor GlassOverWhite { get; } = ThemeColor.CompositeOver(GlassFillValue, ThemeColor.White);

    /// <summary>玻璃层压在**纯黑**壁纸上时的等效底色。</summary>
    public static ThemeColor GlassOverBlack { get; } = ThemeColor.CompositeOver(GlassFillValue, ThemeColor.Black);

    /// <summary>颜色 token 表。</summary>
    public static IReadOnlyList<ThemeColorToken> Colors { get; } =
    [
        // ---- 表面 ----
        new("SurfaceBase", ThemeRamps.White, ThemeRamps.Grey(16), "页面底 / 侧栏底", "colorNeutralBackground1"),
        new("SurfaceWindow", ThemeRamps.White, ThemeRamps.Grey(16), "窗口表面（材质生效时运行时改成半透明，让 Mica 透出来；否则等同 SurfaceBase）", "colorNeutralBackground1"),
        new("SurfaceSecondary", ThemeRamps.Grey(98), ThemeRamps.Grey(12), "内容区分层（比 SurfaceBase 低一层）", "colorNeutralBackground2"),
        new("SurfaceTertiary", ThemeRamps.Grey(96), ThemeRamps.Grey(8), "更低一层（分组块 / 轨道底）", "colorNeutralBackground3"),
        new("SurfaceCard", ThemeRamps.Grey(98), ThemeRamps.Grey(20), "卡片 / 面板", "colorNeutralCardBackground"),
        new("SurfaceCardHover", ThemeRamps.White, ThemeRamps.Grey(24), "卡片悬停", "colorNeutralCardBackgroundHover"),
        new("SurfaceCardPressed", ThemeRamps.Grey(96), ThemeRamps.Grey(18), "卡片按下", "colorNeutralCardBackgroundPressed"),
        new("SurfaceRaised", ThemeRamps.White, ThemeRamps.Grey(16), "浮层（菜单 / 下拉 / 对话框）", "colorNeutralBackground1"),
        new("SurfaceDisabled", ThemeRamps.Grey(94), ThemeRamps.Grey(8), "禁用控件底", "colorNeutralBackgroundDisabled"),
        new("SurfaceOverlay", ThemeRamps.BlackAlpha(50), ThemeRamps.BlackAlpha(50), "模态遮罩", "colorBackgroundOverlay"),
        new("SubtleHover", ThemeRamps.Grey(96), ThemeRamps.Grey(22), "中性悬停底（列表项 / 导航项 / 菜单项 / 按钮）", "colorSubtleBackgroundHover"),
        new("SubtlePressed", ThemeRamps.Grey(88), ThemeRamps.Grey(18), "中性按下底", "colorSubtleBackgroundPressed"),
        new("SubtleSelected", ThemeRamps.Grey(92), ThemeRamps.Grey(20), "中性选中底（列表项 / 导航项 / 分段控件）", "colorSubtleBackgroundSelected"),
        // 悬停 / 选中底之上的文字色：常规主题下与主文本相同；**高对比度下变成系统高亮文字色**
        // （2026-12-10 真机：把交互态映射成 Control 时，那个主题里 Control ≈ 背景 → 悬停完全看不见；
        //   Windows 自己的做法是「高亮底 + 高亮文字」）。
        new("SubtleHoverForeground", ThemeRamps.Grey(14), ThemeRamps.White, "悬停 / 选中底之上的文字与图标", "扩展"),
        // 插件徽标底板：常规主题下与选中底同色；高对比度下不能跟着变成系统高亮色
        // （2026-12-10 真机：所有徽标都变成浅蓝一片，太抢眼）→ 高对比度映射到控件面。
        new("BadgeFill", ThemeRamps.Grey(92), ThemeRamps.Grey(20), "插件徽标底板", "扩展"),

        // ---- 文本 ----
        new("TextPrimary", ThemeRamps.Grey(14), ThemeRamps.White, "主文本", "colorNeutralForeground1"),
        new("TextSecondary", ThemeRamps.Grey(26), ThemeRamps.Grey(84), "次要说明", "colorNeutralForeground2"),
        new("TextTertiary", ThemeRamps.Grey(38), ThemeRamps.Grey(68), "弱提示 / 占位", "colorNeutralForeground3"),
        new("TextDisabled", ThemeRamps.Grey(74), ThemeRamps.Grey(36), "禁用态（WCAG 豁免）", "colorNeutralForegroundDisabled"),
        new("TextOnBrand", ThemeRamps.White, ThemeRamps.White, "强调色填充之上的文字（官方恒为白；系统强调色过亮时由 ThemeAccent 改判为黑）", "colorNeutralForegroundOnBrand"),

        // ---- 描边 ----
        new("StrokeDefault", ThemeRamps.Grey(82), ThemeRamps.Grey(40), "控件 / 容器边框", "colorNeutralStroke1"),
        new("StrokeHover", ThemeRamps.Grey(78), ThemeRamps.Grey(46), "边框悬停", "colorNeutralStroke1Hover"),
        new("StrokePressed", ThemeRamps.Grey(70), ThemeRamps.Grey(42), "边框按下", "colorNeutralStroke1Pressed"),
        new("StrokeDivider", ThemeRamps.Grey(88), ThemeRamps.Grey(32), "分隔线", "colorNeutralStroke2"),
        new("StrokeSubtle", ThemeRamps.Grey(94), ThemeRamps.Grey(24), "更弱的分隔（卡片内部分隔）", "colorNeutralStroke3"),
        new("StrokeAccessible", ThemeRamps.Grey(38), ThemeRamps.Grey(68), "需要 3:1 非文本对比度的控件边界（开关轨道 / 未选复选框）", "colorNeutralStrokeAccessible"),
        new("StrokeDisabled", ThemeRamps.Grey(88), ThemeRamps.Grey(26), "禁用控件边框", "colorNeutralStrokeDisabled"),
        new("StrokeOnBrand", ThemeRamps.White, ThemeRamps.Grey(16), "强调色填充之上的边框", "colorNeutralStrokeOnBrand"),
        new("StrokeAlpha", ThemeRamps.BlackAlpha(5), ThemeRamps.WhiteAlpha(10), "材质表面上的发丝线（不抢戏）", "colorNeutralStrokeAlpha"),

        // ---- 滚动条滑块（扩展：官方没有滚动条 token）----
        // 静止态必须是**半透明**的：窗口底色是 Mica（会采样到壁纸），不透明灰在灰色壁纸上会与底色完全相同 → 看不见
        // （2026-12-10 实测：静止态整条与背景同色，hover 才显形）。Win11 自己的滑块也是半透明黑 / 白。
        new("ScrollThumbRest", ThemeRamps.BlackAlpha(40), ThemeRamps.WhiteAlpha(40), "滚动条滑块静止态（半透明：压在任何底色上都可见）", "扩展"),

        // ---- 浮层阴影色（扩展：官方 shadow 是 key + ambient 双层黑，WPF 只有单层 DropShadowEffect）----
        new("Shadow", ThemeRamps.Black, ThemeRamps.Black, "浮层阴影色（DropShadowEffect 用；透明度由效果自己的 Opacity 控制）", "扩展"),

        // ---- 强调（运行时被系统强调色覆盖，见 ThemeService / ThemeAccent）----
        new("AccentBase", AccentLightDefault, AccentDarkDefault, "强调色填充（主按钮 / 选中勾选 / 开关轨道）", "colorBrandBackground"),
        new("AccentHover", ThemeRamps.Brand(70), ThemeRamps.Brand(80), "强调色填充悬停", "colorBrandBackgroundHover"),
        new("AccentPressed", ThemeRamps.Brand(40), ThemeRamps.Brand(40), "强调色填充按下", "colorBrandBackgroundPressed"),
        new("AccentSubtle", ThemeRamps.Brand(160), ThemeRamps.Brand(20), "强调色弱背景（选中项 / 提示块）", "colorBrandBackground2"),
        new("AccentForeground", ThemeRamps.Brand(80), ThemeRamps.Brand(100), "强调色文字 / 图标 / 焦点环（不是填充）", "colorBrandForeground1"),
        new("OnAccent", ThemeRamps.White, ThemeRamps.White, "强调色之上的文字", "colorNeutralForegroundOnBrand"),
        new("FocusInner", ThemeRamps.White, ThemeRamps.Black, "焦点环内侧的对比描边（与 AccentForeground 组成双层焦点环）", "colorStrokeFocus1"),

        // ---- 状态（前景 / 背景 / 描边三件套）----
        new("Danger", ThemeRamps.Cranberry(ThemeRampVariant.Shade10), ThemeRamps.Cranberry(ThemeRampVariant.Tint30), "危险 / 错误文字", "colorStatusDangerForeground1"),
        new("DangerBg", ThemeRamps.Cranberry(ThemeRampVariant.Tint60), ThemeRamps.Cranberry(ThemeRampVariant.Shade40), "危险提示块底", "colorStatusDangerBackground1"),
        new("DangerBgStrong", ThemeRamps.Cranberry(ThemeRampVariant.Tint40), ThemeRamps.Cranberry(ThemeRampVariant.Shade30), "危险提示块底（强）", "colorStatusDangerBackground2"),
        new("DangerBorder", ThemeRamps.Cranberry(ThemeRampVariant.Tint40), ThemeRamps.Cranberry(ThemeRampVariant.Primary), "危险提示块描边", "colorStatusDangerBorder1"),
        new("Success", ThemeRamps.Green(ThemeRampVariant.Shade10), ThemeRamps.Green(ThemeRampVariant.Tint30), "成功文字", "colorStatusSuccessForeground1"),
        new("SuccessBg", ThemeRamps.Green(ThemeRampVariant.Tint60), ThemeRamps.Green(ThemeRampVariant.Shade40), "成功提示块底", "colorStatusSuccessBackground1"),
        new("SuccessBgStrong", ThemeRamps.Green(ThemeRampVariant.Tint40), ThemeRamps.Green(ThemeRampVariant.Shade30), "成功提示块底（强）", "colorStatusSuccessBackground2"),
        new("SuccessBorder", ThemeRamps.Green(ThemeRampVariant.Tint40), ThemeRamps.Green(ThemeRampVariant.Primary), "成功提示块描边", "colorStatusSuccessBorder1"),
        new("Warning", ThemeRamps.Orange(ThemeRampVariant.Shade20), ThemeRamps.Orange(ThemeRampVariant.Tint30), "警告文字", "colorStatusWarningForeground1"),
        new("WarningBg", ThemeRamps.Orange(ThemeRampVariant.Tint60), ThemeRamps.Orange(ThemeRampVariant.Shade40), "警告提示块底", "colorStatusWarningBackground1"),
        new("WarningBgStrong", ThemeRamps.Orange(ThemeRampVariant.Tint40), ThemeRamps.Orange(ThemeRampVariant.Shade30), "警告提示块底（强）", "colorStatusWarningBackground2"),
        new("WarningBorder", ThemeRamps.Orange(ThemeRampVariant.Tint40), ThemeRamps.Orange(ThemeRampVariant.Primary), "警告提示块描边", "colorStatusWarningBorder1"),
        new("Info", ThemeRamps.Blue(ThemeRampVariant.Primary), ThemeRamps.Blue(ThemeRampVariant.Tint30), "信息（v9 没有 info 状态色，用 blue 色阶）", "colorPaletteBlueBackground3"),

        // ---- 副屏玻璃层（扩展）----
        new("GlassFill", GlassFillValue, GlassFillValue, "副屏卡片玻璃层（半透明深色 + 背景模糊，压在壁纸上）", "扩展"),
        new("GlassStroke", ThemeRamps.WhiteAlpha(20), ThemeRamps.WhiteAlpha(20), "玻璃层描边", "colorNeutralStrokeAlpha2"),
        new("GlassStrokeHover", ThemeRamps.WhiteAlpha(40), ThemeRamps.WhiteAlpha(40), "玻璃层描边（悬停 / 选中）", "扩展（Global.Color.WhiteAlpha.40）"),
        new("GlassHighlight", ThemeRamps.WhiteAlpha(10), ThemeRamps.WhiteAlpha(10), "玻璃层顶部高光", "colorNeutralStrokeAlpha"),

        // ---- 副屏数据色板（扩展：语义是「哪一路指标」，值取官方 palette）----
        new("DataCpu", ThemeRamps.Blue(ThemeRampVariant.Tint30), ThemeRamps.Blue(ThemeRampVariant.Tint30), "数据色：CPU", "扩展（Global.Color.Blue.Tint30）"),
        new("DataMem", ThemeRamps.Marigold(ThemeRampVariant.Tint30), ThemeRamps.Marigold(ThemeRampVariant.Tint30), "数据色：内存", "扩展（Global.Color.Marigold.Tint30）"),
        new("DataGpu", ThemeRamps.Seafoam(ThemeRampVariant.Tint30), ThemeRamps.Seafoam(ThemeRampVariant.Tint30), "数据色：GPU", "扩展（Global.Color.Seafoam.Tint30）"),
        new("DataHot", ThemeRamps.Red(ThemeRampVariant.Tint30), ThemeRamps.Red(ThemeRampVariant.Tint30), "数据色：过热", "扩展（Global.Color.Red.Tint30）"),
    ];

    /// <summary>数值 token 表。</summary>
    public static IReadOnlyList<ThemeNumberToken> Numbers { get; } =
    [
        // ---- 圆角 ----
        new("RadiusSmall", 2, "px", "圆角：小（标签 / 徽标 / 进度条）", "borderRadiusSmall"),
        new("RadiusMedium", 4, "px", "圆角：中（控件默认）", "borderRadiusMedium"),
        new("RadiusLarge", 6, "px", "圆角：较大（分段控件 / 小面板）", "borderRadiusLarge"),
        new("RadiusXLarge", 8, "px", "圆角：大（卡片 / 浮层）", "borderRadiusXLarge"),
        new("RadiusCard", 12, "px", "圆角：副屏大卡片（= 官方 2XLarge）", "borderRadius2XLarge"),
        new("RadiusCircular", 10000, "px", "圆角：全圆（开关轨道 / 药丸）", "borderRadiusCircular"),

        // ---- 间距（4px 基准，官方 ramp 含 2/6/10 三个对齐档）----
        new("Space2", 2, "px", "间距 2", "size20"),
        new("Space4", 4, "px", "间距 4", "size40"),
        new("Space6", 6, "px", "间距 6", "size60"),
        new("Space8", 8, "px", "间距 8", "size80"),
        new("Space10", 10, "px", "间距 10", "size100"),
        new("Space12", 12, "px", "间距 12", "size120"),
        new("Space16", 16, "px", "间距 16", "size160"),
        new("Space20", 20, "px", "间距 20", "size200"),
        new("Space24", 24, "px", "间距 24", "size240"),
        new("Space28", 28, "px", "间距 28", "size280"),
        new("Space32", 32, "px", "间距 32", "size320"),
        new("Space36", 36, "px", "间距 36", "size360"),
        new("Space40", 40, "px", "间距 40", "size400"),
        new("Space48", 48, "px", "间距 48", "size480"),

        // ---- 字阶（Windows ramp）----
        new("FontSizeCaption", 12, "px", "字阶 Caption", "Caption"),
        new("FontSizeBody", 14, "px", "字阶 Body（默认）", "Body"),
        new("FontSizeBodyLarge", 18, "px", "字阶 Body large", "BodyLarge"),
        new("FontSizeSubtitle", 20, "px", "字阶 Subtitle", "Subtitle"),
        new("FontSizeTitle", 28, "px", "字阶 Title", "Title"),
        new("FontSizeLargeTitle", 40, "px", "字阶 Large Title", "LargeTitle"),
        new("FontSizeDisplay", 68, "px", "字阶 Display（副屏读数）", "Display"),

        new("LineHeightCaption", 16, "px", "行高 Caption", "Caption"),
        new("LineHeightBody", 20, "px", "行高 Body", "Body"),
        new("LineHeightBodyLarge", 24, "px", "行高 Body large", "BodyLarge"),
        new("LineHeightSubtitle", 28, "px", "行高 Subtitle", "Subtitle"),
        new("LineHeightTitle", 36, "px", "行高 Title", "Title"),
        new("LineHeightLargeTitle", 52, "px", "行高 Large Title", "LargeTitle"),
        new("LineHeightDisplay", 92, "px", "行高 Display", "Display"),

        new("FontWeightRegular", 400, "", "常规字重", "Regular"),
        new("FontWeightSemiBold", 600, "", "半粗字重（层级靠它，不靠颜色）", "Semibold"),
        new("FontWeightBold", 700, "", "粗体（极少用，仅强调数字）", "Bold"),

        // ---- 控件 / 导航 / 图标度量 ----
        new("ControlHeight", 32, "px", "控件标准高度（按钮 / 输入框 / 下拉）", "ControlHeight"),
        new("NavItemHeight", 36, "px", "设置窗口导航项高度", "NavigationViewItemHeight"),
        new("NavPaneWidth", 248, "px", "设置窗口导航栏宽度（扩展：窗口默认 980 宽，官方 320 放不下）", "扩展"),
        new("ContentMaxWidth", 1000, "px", "设置页内容列最大宽度（官方建议 1000–1100）", "SettingsContentMaxWidth"),
        new("IconSizeSmall", 12, "px", "图标：仅传达信息，不可交互", "IconSizeSmall"),
        new("IconSize", 16, "px", "图标：导航 / 列表 / 按钮内", "IconSize"),
        new("IconSizeLarge", 20, "px", "图标：对话框 / 工具条", "IconSizeLarge"),
        new("IconSizeXLarge", 24, "px", "图标：空状态 / 引导", "IconSizeXLarge"),
        new("InputWidth", 260, "px", "输入框 / 下拉框标准宽度", "扩展（控件宽度三档之一）"),
        new("InputWidthNarrow", 160, "px", "短输入宽度（按键名 / 数量 / 间隔）", "扩展（控件宽度三档之一）"),

        // ---- 控件内部度量（官方只给原则，具体数值是本项目的扩展）----
        new("IconColumnWidth", 20, "px", "导航项图标列宽（图标 16 + 间隙 4）", "扩展"),
        new("ControlCheckSize", 18, "px", "复选框方框边长", "扩展"),
        new("ToggleTrackWidth", 40, "px", "开关轨道宽", "扩展"),
        new("ToggleTrackHeight", 20, "px", "开关轨道高", "扩展"),
        new("ToggleThumbSize", 12, "px", "开关滑块直径", "扩展"),
        new("NavIndicatorHeight", 16, "px", "导航选中竖条高度", "扩展"),
        new("ScrollBarWidth", 12, "px", "滚动条轨道宽度上限（滑块自己定宽居中；宿主模板写死的 17 会被 MaxWidth 夹回来）", "扩展"),
        new("ScrollThumbWidth", 4, "px", "滚动条滑块静止宽度（Win11 细滚动条观感）", "扩展"),
        new("ScrollThumbHoverWidth", 8, "px", "滚动条滑块悬停 / 拖动宽度", "扩展"),
        new("ProgressBarHeight", 6, "px", "进度条 / 用量条高度", "扩展"),
        new("TrayMenuMinWidth", 200, "px", "托盘菜单最小宽度（短菜单不至于缩成一条）", "扩展"),
        new("GlassBlur", 30, "px", "副屏玻璃层的背景模糊半径（Acrylic 观感）", "扩展"),
        new("GlassSaturation", 1.4, "", "副屏玻璃层的背景饱和度提升倍数", "扩展"),

        // ---- 描边宽度 ----
        new("StrokeWidthThin", 1, "px", "描边：常规", "strokeWidthThin"),
        new("StrokeWidthThick", 2, "px", "描边：焦点环 / 选中", "strokeWidthThick"),
        new("StrokeWidthThicker", 3, "px", "描边：导航选中竖条", "strokeWidthThicker"),
        new("FocusStrokeWidth", 2, "px", "焦点环外环粗细", "FocusStrokeWidth"),

        // ---- 动效时长 ----
        new("DurationUltraFast", 50, "ms", "动效：极快（微反馈）", "durationUltraFast"),
        new("DurationFaster", 100, "ms", "动效：快（悬停反馈）", "durationFaster"),
        new("DurationFast", 150, "ms", "动效：较快（开关 / 小位移）", "durationFast"),
        new("DurationNormal", 200, "ms", "动效：常规", "durationNormal"),
        new("DurationGentle", 250, "ms", "动效：舒缓（对话框进场）", "durationGentle"),
        new("DurationSlow", 300, "ms", "动效：慢（页面切换）", "durationSlow"),
        new("DurationSlower", 400, "ms", "动效：更慢（大型容器变换）", "durationSlower"),
        new("DurationUltraSlow", 500, "ms", "动效：最慢（几乎不用）", "durationUltraSlow"),
    ];

    /// <summary>文本 token 表。</summary>
    public static IReadOnlyList<ThemeTextToken> Texts { get; } =
    [
        new("FontFamilyText", "Segoe UI Variable Text, Segoe UI, Microsoft YaHei, sans-serif", "正文字体族", "FontFamilyBase"),
        new("FontFamilyDisplay", "Segoe UI Variable Display, Segoe UI, Microsoft YaHei, sans-serif", "标题字体族", "FontFamilyDisplay"),
        new("FontFamilyIcon", "Segoe Fluent Icons, Segoe MDL2 Assets", "图标字体族（Win11 用 Fluent Icons，Win10 回退 MDL2）", "FontFamilyIcon"),

        new("EasingStandard", "cubic-bezier(0.33, 0, 0.67, 1)", "标准缓动（进出场通用）", "curveEasyEase"),
        new("EasingEasyEaseMax", "cubic-bezier(0.8, 0, 0.2, 1)", "强缓动（大幅位移）", "curveEasyEaseMax"),
        new("EasingDecelerate", "cubic-bezier(0, 0, 0, 1)", "减速进场", "curveDecelerateMid"),
        new("EasingAccelerate", "cubic-bezier(1, 0, 1, 1)", "加速退场", "curveAccelerateMid"),

        // 阴影 = key（定向、定义边缘）+ ambient（弥散、表达距离）双层（官方 elevation）。
        // **Windows 上用描边代替 key shadow** → 卡片不靠阴影抬起，阴影只留给浮层。
        new("Shadow2", "0 1px 2px rgba(0, 0, 0, 0.14), 0 0 2px rgba(0, 0, 0, 0.12)", "阴影：贴地卡片（配合描边）", "shadow2"),
        new("Shadow4", "0 2px 4px rgba(0, 0, 0, 0.14), 0 0 2px rgba(0, 0, 0, 0.12)", "阴影：悬浮按钮 / 工具条", "shadow4"),
        new("Shadow8", "0 4px 8px rgba(0, 0, 0, 0.14), 0 0 2px rgba(0, 0, 0, 0.12)", "阴影：命令栏 / 提示气泡", "shadow8"),
        new("Shadow16", "0 8px 16px rgba(0, 0, 0, 0.14), 0 0 2px rgba(0, 0, 0, 0.12)", "阴影：弹出层（下拉 / 菜单）", "shadow16"),
        new("Shadow28", "0 14px 28px rgba(0, 0, 0, 0.24), 0 0 8px rgba(0, 0, 0, 0.20)", "阴影：侧栏 / 底部面板", "shadow28"),
        new("Shadow64", "0 32px 64px rgba(0, 0, 0, 0.24), 0 0 8px rgba(0, 0, 0, 0.20)", "阴影：对话框", "shadow64"),
    ];

    /// <summary>
    /// **扩展登记簿**：不在 Fluent 2 官方 token 表里的取值/语义，必须在这里逐条写明理由。
    /// 门禁（<c>ThemeTokensTests</c>）会检查「token 表里出现的扩展必须登记、登记的扩展必须真的被用到」。
    /// </summary>
    public static IReadOnlyList<(string Token, string Reason)> Extensions { get; } =
    [
        ("GlassFill", "副屏玻璃层：v9 没有材质叠层 token（web 无 Mica/Acrylic）。参照 WinUI AcrylicInAppFill 的 0.85 不透明度，"
            + "底色取更暗的 grey10 并把不透明度提到 0.9 —— 实测 0.72 时次要文字压在纯白壁纸上只有 3.07:1（不达 4.5）。"),
        ("GlassStrokeHover", "玻璃层描边悬停态：官方没有玻璃层 token，取 whiteAlpha40（比静态描边的 whiteAlpha20 亮一档）。"),
        ("BadgeFill", "插件徽标底板：常规主题下与 SubtleSelected 同色；高对比度下映射到控件面"
            + "（跟着选中底变成系统高亮色会让满屏徽标都很抢眼）。"),
        ("SubtleHoverForeground", "悬停 / 选中底之上的文字色：常规主题下等同主文本；高对比度下映射到系统高亮文字色"
            + "（交互态底色映射到系统高亮色，文字必须跟着换成高亮文字色，否则白字压浅蓝底看不清）。"),
        ("ScrollThumbRest", "滚动条滑块静止态：官方没有滚动条 token。取 blackAlpha40 / whiteAlpha40 —— "
            + "窗口底色是 Mica（采样壁纸），不透明灰会和底色撞色而看不见（2026-12-10 实测）。"),
        ("DataCpu", "副屏数据色板：CPU。值取官方 blue 色阶 tint30，语义是「哪一路指标」，不随主题变。"),
        ("DataMem", "副屏数据色板：内存。值取官方 marigold 色阶 tint30。"),
        ("DataGpu", "副屏数据色板：GPU。值取官方 seafoam 色阶 tint30。"),
        ("DataHot", "副屏数据色板：过热。值取官方 red 色阶 tint30。"),
        ("NavPaneWidth", "设置窗口导航栏宽度：官方 NavigationView 展开态是 320，本项目窗口默认 980 宽，320 会把内容列挤到 600 以下。"),
        ("InputWidth", "控件宽度三档之一（输入 260 / 短输入 160 / 按钮按内容）：官方只给「输入类限宽」的原则，不给具体数值。"),
        ("InputWidthNarrow", "控件宽度三档之一：短输入 160。"),
        ("IconColumnWidth", "导航项图标列宽：图标 16 + 间隙 4，保证无图标的子项文字也能对齐。"),
        ("ControlCheckSize", "复选框方框边长 18：官方只给「触控目标 ≥ 32」的原则。"),
        ("ToggleTrackWidth", "开关轨道 40×20：官方 ToggleSwitch 的默认尺寸（WinUI 为 40×20）。"),
        ("ToggleTrackHeight", "开关轨道高 20。"),
        ("ToggleThumbSize", "开关滑块直径 12。"),
        ("NavIndicatorHeight", "导航选中竖条 3×16（WinUI NavigationView 指示条尺寸）。"),
        ("ScrollBarWidth", "滚动条轨道宽 12：宿主模板（ScrollViewer 默认模板）写死的 17 是本地值，"
            + "样式里的 Width 压不过它，只能用 MaxWidth 夹；滑块自己定宽居中，不依赖轨道宽度。"),
        ("ScrollThumbWidth", "滚动条滑块静止宽 4：旧的 6px 实心滑块在深色下太重（2026-12-10 目检）；"
            + "官方没有滚动条 token。"),
        ("ScrollThumbHoverWidth", "滚动条滑块悬停 / 拖动宽 8：悬停展开是 Win11 的手感。"),
        ("Shadow", "浮层阴影色：官方 shadow 的 key / ambient 都是黑；WPF 只有单层 DropShadowEffect，"
            + "所以颜色走 token、透明度由效果的 Opacity 给（参数是官方 shadow16 / shadow8 的单层近似）。"),
        ("ProgressBarHeight", "进度条 / 用量条高 6。"),
        ("TrayMenuMinWidth", "托盘菜单最小宽 200：官方菜单有最小宽度，短文本的菜单不至于缩成一条。"),
        ("GlassBlur", "副屏玻璃层模糊半径 30px：参照 WinUI Acrylic 的模糊强度；v9 没有材质 token。"),
        ("GlassSaturation", "副屏玻璃层饱和度 ×1.4：Acrylic 会把背景提饱和，否则模糊后发灰。"),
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
}
