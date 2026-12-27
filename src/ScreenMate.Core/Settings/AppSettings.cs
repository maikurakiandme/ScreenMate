namespace ScreenMate.Core.Settings;

using ScreenMate.Core.Themes;

/// <summary>壁纸轮播顺序。</summary>
public enum WallpaperOrder
{
    /// <summary>按文件名顺序。</summary>
    Sequential,

    /// <summary>随机（不重复上一张）。</summary>
    Random,
}

/// <summary>壁纸填充方式。</summary>
public enum WallpaperFit
{
    /// <summary>填满副屏（裁切多余部分）。</summary>
    Cover,

    /// <summary>完整显示（留黑边）。</summary>
    Contain,
}

/// <summary>
/// 网络壁纸来源（<c>None</c> = 用本地壁纸路径）。来源约束 = 零配置
/// （不注册 / 不登录 / 不填 key），选型与实测见 <c>NetworkWallpaperSources</c>。
/// </summary>
public enum WallpaperNetworkSource
{
    /// <summary>不用网络壁纸（本地图片 / 文件夹）。</summary>
    None,

    /// <summary>必应每日一图（cn.bing.com，UHD 4K，近 8 天，含版权说明）。</summary>
    BingDaily,

    /// <summary>旧「随机美图」（Picsum，国外链路不稳，已停用；读取旧设置时归一化到国内来源）。</summary>
    PicsumRandom,

    /// <summary>旧「地球每日照」（NASA EPIC，国外链路不稳，已停用；读取旧设置时归一化到必应）。</summary>
    NasaEpic,

    /// <summary>小鸟壁纸 · 风景大片（国内图库，4K 原图）。</summary>
    BirdPaperScenery,

    /// <summary>小鸟壁纸 · 小清新（国内图库，4K 原图）。</summary>
    BirdPaperFresh,

    /// <summary>小鸟壁纸 · 萌宠动物（国内图库，4K 原图）。</summary>
    BirdPaperAnimals,
}

/// <summary>
/// 应用设置（%APPDATA%\ScreenMate\settings.json）。
/// 字段只增不删不改语义（兼容约定见 docs/design/02-plugin-api-v1.md「版本与兼容」）。
/// </summary>
public sealed class AppSettings
{
    /// <summary>开机自启（写 HKCU Run 项，默认关）。</summary>
    public bool StartWithWindows { get; set; }

    /// <summary>仪表盘网格列数（设计决议：v1 固定 4 列）。</summary>
    public int DashboardColumns { get; set; } = 4;

    /// <summary>过界手势修饰键（设计决议：默认 Alt，长按解锁、松开裁回）。</summary>
    public string GestureModifier { get; set; } = "Alt";

    /// <summary>紧急恢复热键（任何状态强制回 Normal）。</summary>
    public string EmergencyHotkey { get; set; } = "Ctrl+Alt+M";

    /// <summary>插件 net.fetch 网络代理总开关。</summary>
    public bool NetProxyEnabled { get; set; } = true;

    /// <summary>壁纸路径：空 = 无壁纸；文件 = 单图；目录 = 轮播。</summary>
    public string WallpaperPath { get; set; } = string.Empty;

    /// <summary>壁纸轮播间隔（秒）。</summary>
    public int WallpaperIntervalSeconds { get; set; } = 30;

    /// <summary>壁纸轮播顺序。</summary>
    public WallpaperOrder WallpaperOrder { get; set; } = WallpaperOrder.Sequential;

    /// <summary>壁纸填充方式。</summary>
    public WallpaperFit WallpaperFit { get; set; } = WallpaperFit.Cover;

    /// <summary>网络壁纸来源（None = 本地图片 / 文件夹；选了来源时忽略 WallpaperPath）。</summary>
    public WallpaperNetworkSource WallpaperNetworkSource { get; set; } = WallpaperNetworkSource.None;

    /// <summary>被禁用的插件 id 列表（不在列表中的插件默认启用）。</summary>
    public List<string> DisabledPlugins { get; set; } = new();
    /// <summary>插件显示顺序（插件 id 列表；未列出的插件按 id 字母序排在后面）。</summary>
    public List<string> PluginOrder { get; set; } = new();

    /// <summary>
    /// 副屏布局模式：
    /// - <c>grid</c>：固定网格（默认，列数见 <see cref="DashboardColumns" />）；
    /// - <c>free</c>：用户拖拽出来的自由布局（位置尺寸见 <see cref="Layout" />）。
    /// 见 docs/design/13-cursor-boundary-and-layout.md。
    /// </summary>
    public string LayoutMode { get; set; } = LayoutModes.Grid;

    /// <summary>自由布局：卡片 id → 位置尺寸（比例，0..1）。</summary>
    public List<LayoutItem> Layout { get; set; } = new();

    /// <summary>布局编辑器辅助偏好（网格显隐 / 吸附 / 密度；docs/design/23）。</summary>
    public LayoutEditorPrefs LayoutEditor { get; set; } = new();

    /// <summary>副屏场景预设（显示哪些插件 + 壁纸 + 列数，一键切换；见 docs/design/05-dashboard-scenes.md）。</summary>
    public List<Scene> Scenes { get; set; } = new();

    /// <summary>当前场景 id（仅标记，供托盘勾选显示；空 = 未关联场景）。</summary>
    public string ActiveSceneId { get; set; } = string.Empty;

    /// <summary>接管的副屏 id（Win32 设备名，如 \\.\DISPLAY2；空 = 自动取第一块副屏）。</summary>
    public string SecondaryScreenId { get; set; } = string.Empty;

    /// <summary>
    /// 插上副屏总是自动接管（覆盖记忆意图 <see cref="LastTakeoverIntent" />；默认关）。
    /// 关着时按记忆意图：拔掉前是接管态 → 插回自动接管；手动退出过 → 插回不接管。
    /// 见 docs/design/22-topology-change-and-auto-takeover.md。
    /// </summary>
    public bool AutoTakeoverOnConnect { get; set; }

    /// <summary>
    /// 记忆的接管意图（非用户编辑项）：进入接管记 true，手动退出 / 紧急恢复记 false，
    /// 被动拔屏保持原值。跨重启持久化 → 「开机插着屏且上次是接管态」也自动接管。
    /// </summary>
    public bool LastTakeoverIntent { get; set; }

    /// <summary>
    /// 光标边界模式：
    /// - <c>auto</c>（默认，推荐）：按系统 MPO 状态自动挑（关 → 精确、开 → 智能）。
    ///   不是第四种策略，而是「帮你挑对的那个」；第一次安装选它就行。
    /// - <c>smart</c>：接缝裁剪光标——系统光标位图在接缝侧裁透明 →
    ///   副屏边缘不出现光标碎片，且热点仍能到屏幕最边缘。见 docs/design/21-seam-clipped-cursor.md。
    /// - <c>exact</c>：裁剪矩形 = 主屏完整矩形 → 光标能到屏幕最边缘，和单屏一样；
    ///   代价是光标图像可能有一小截画到旁边的显示器上（副屏左缘出现一块光标碎片）。
    /// - <c>conservative</c>：裁剪矩形在相邻边按光标墨迹范围内缩 → 图像绝不越界，
    ///   代价是那一条边差一个光标宽度够不到。
    /// 见 docs/design/14-cursor-boundary-and-layout-fix.md。
    ///
    /// <para>生效模式由 <c>CursorBoundaryModes.ResolveEffective</c> 解算，<b>不回写</b>本字段
    /// （启动时回写过一次，「自动」就被固化成具体模式，设置页再也看不到自动；2026-12-12 修）。</para>
    /// </summary>
    public string CursorBoundaryMode { get; set; } = CursorBoundaryModes.Auto;

    /// <summary>
    /// 接管期间是否启用「无接缝布局」：把副屏在虚拟桌面上挪到与主屏**不共享任何一条边**
    /// （docs/design/37）。
    ///
    /// <para><b>为什么</b>：硬件光标平面按输出矩形绘制 → 主屏贴边时越过接缝的墨迹会被副屏画出来
    /// （异缩放下就是「放大的鼠标」）。应用层只能钳住热点（→ 死区）或裁系统光标位图
    /// （→ 应用一 <c>SetCursor</c> 就失效），所以游戏用私有光标时永远是死区。
    /// 接管模式下副屏只显示我们的仪表盘，**它在桌面上的位置没人看得见** →
    /// 挪到不共享边 → 碎片物理上不存在，且**不需要任何位置内缩**（死区为零）。
    /// 2026-12-07 真机验证：右缘无碎片 + 热点能到最后一列。</para>
    ///
    /// <para><b>代价</b>：进入 / 退出接管会各改一次显示配置（屏幕闪一下、全局 <c>WM_DISPLAYCHANGE</c>；
    /// 正在独占全屏的游戏可能被踢出全屏）。**不写数据库** → 用户原布局重启即恢复。</para>
    ///
    /// <para>关掉它就退回旧行为（位图裁剪 + 位置内缩）。</para>
    /// </summary>
    public bool SeamFreeLayout { get; set; } = true;


    /// <summary>
    /// 界面主题模式（docs/design/38）：
    /// - <c>auto</c>（默认）：跟随系统深浅色；
    /// - <c>light</c> / <c>dark</c>：强制。
    ///
    /// <para><b>只作用于设置窗口与欢迎窗口</b>；副屏仪表盘恒定深色玻璃层
    /// （要压在任意壁纸上都能看清，见 docs/design/38 §4.1）。</para>
    /// </summary>
    public ThemeMode AppTheme { get; set; } = ThemeMode.Auto;

    /// <summary>
    /// 强调色模式（2026-12-12）：<c>system</c>（默认）= 跟随系统「个性化 → 颜色」；
    /// <c>custom</c> = 用自定义颜色（预设色块或用户输入）。
    /// 派生（悬停 / 按下 / 文字色）仍由 ThemeAccent 统一算，只是基色来源多一条路。
    /// </summary>
    public AccentMode AccentMode { get; set; } = AccentMode.System;

    /// <summary>自定义强调色（#RRGGBB；仅 AccentMode = Custom 时生效，写坏当跟随系统）。</summary>
    public string AccentColor { get; set; } = string.Empty;

    /// <summary>
    /// 旧版「副屏卡片背景模糊」开关（只作旧设置文件兼容）。
    /// 新设置写 <see cref="DashboardCardBlur" />；它缺省时才会回落到这里（开 = 30px，关 = 0）。
    /// </summary>
    public bool DashboardBlur { get; set; } = true;

    /// <summary>
    /// 全部副屏卡片的底版不透明度（百分比，0–100；默认 76；0 = 完全透明）。
    /// 取值 / 钳制 / 填充色拼接见 <see cref="CardAppearance" />（docs/design/40 §2.5、47）。
    /// </summary>
    public int DashboardCardOpacity { get; set; } = CardAppearance.DefaultOpacityPercent;

    /// <summary>
    /// 全部副屏卡片的背景模糊半径（px，0–60；0 = 关闭）。
    /// <c>null</c> = 旧设置文件里没有这一项（按 <see cref="DashboardBlur" /> 兼容映射）。
    /// </summary>
    public int? DashboardCardBlur { get; set; }

    /// <summary>全部副屏卡片是否显示外框线（默认显示）。</summary>
    public bool DashboardCardBorder { get; set; } = CardAppearance.DefaultBorder;

    /// <summary>是否启用智能卡片底色（从当前壁纸取色并适配文字 / 描边；默认开，docs/design/45、47）。</summary>
    public bool DashboardCardSmartColor { get; set; } = CardAppearance.DefaultSmartColor;

    /// <summary>
    /// 副屏皮肤（<see cref="DashboardSkins" />；默认 <c>standard</c>，官方预设「舷窗」用 <c>cockpit</c>）。
    /// 皮肤只决定四个内置插件与卡片外壳的视觉语言，不改插件功能与数据（docs/design/48）。
    /// </summary>
    public string DashboardSkin { get; set; } = DashboardSkins.Standard;

    /// <summary>
    /// 副屏渲染性能档位（<c>performance</c> / <c>balanced</c> / <c>saver</c>，见
    /// <see cref="PerformanceTiers" /> 与 docs/research/10-scale-to-100-plugins.md）。
    /// 档位决定同时动画卡片数、光效层与背景模糊；未知值按平衡处理。
    /// </summary>
    public string PerformanceTier { get; set; } = PerformanceTiers.Balanced;

    /// <summary>托盘右键菜单用 Fluent（WPF）菜单；关掉则回到系统（WinForms）菜单。</summary>
    public bool UseFluentTrayMenu { get; set; } = true;

    /// <summary>宿主应用（被托管到副屏的第三方窗口）。</summary>
    public HostedAppSettings HostedApp { get; set; } = new();
}
