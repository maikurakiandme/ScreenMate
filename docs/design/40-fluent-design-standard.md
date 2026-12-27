# 40 Fluent 设计规范（ScreenMate 设计系统的唯一权威）

> 结论先行：
> ① **本文件是设计规范**——后续所有界面开发只照它执行；38 / 39 是**过程记录**（怎么走到今天的），
>    它们的实锤知识仍然有效，但「现在必须怎么做」以本文件为准。
> ② **取值只有一个来源**：Fluent 2 官方 token。颜色一律引用 `Core/Themes/ThemeRamps.cs`
>    （官方 global token 的色阶表），语义对齐官方 alias（每个 token 的 `Alias` 字段写明官方名）；
>    产物（`tokens.css` / `Tokens.*.xaml` / `Metrics.xaml`）**由 `tools/theme-gen` 生成，不许手改**。
> ③ **扩展必须登记**：官方没有的取值/语义（副屏玻璃层、数据色板、控件内部度量）逐条写在
>    `ThemeTokens.Extensions`，不登记不准加——门禁会红。
> ④ **三道门禁**：`ThemeTokensTests`（取值必须在官方 ramp 上 / 扩展必须登记 / 对比度）、
>    `ThemeArtifactTests`（产物 == 生成器输出）、`tools/check-design.py`（页面与样式里不许有颜色字面量、
>    尺寸不许跑到 ramp 外、图标码位必须渲染验证过）。三道都在 `tools/check.ps1` 里。
> ⑤ **明确不做**：WinUI 3 迁移、WPF-UI / Fluent Web Components、自绘标题栏、强制第三方插件的内部样式。
>    （托盘右键菜单 **2026-12-10 已做**：Fluent 菜单 + WinForms 回退，见 §七。）

状态：**现行**（2026-12-10 起）。配套实现见 §十一「落地清单」。

---

## 一、体系结构：三层 token + 生成产物

```
官方 global token           官方 alias token                本项目 token                产物（生成）
ThemeRamps.cs         →   （Alias 字段记名字）   →   ThemeTokens.cs        →   tools/theme-gen
grey / brand /             colorNeutralBackground1        SurfaceBase …              tokens.css
cranberry / green /        colorBrandForeground1           AccentForeground …         Tokens.Light.xaml
orange / blue / …          colorStatusDangerBackground1    DangerBg …                 Tokens.Dark.xaml
whiteAlpha / blackAlpha    …                                …                          Metrics.xaml
```

规则：

1. **十六进制只允许出现在 `ThemeRamps.cs`**（逐个抄自 `microsoft/fluentui` 的
   `packages/tokens/src/global/colors.ts`）。`ThemeTokens.cs` 里只能写 `ThemeRamps.Grey(84)` 这种引用。
2. **每个 token 必须写 `Alias`**（对应的官方 alias 名）。写不出官方名 = 你是扩展 → 登记到 `Extensions`。
3. **产物不许手改**。改了 `ThemeTokens` / `ThemeRamps` 之后跑：
   `dotnet run --project tools/theme-gen -- --write`；CI 用 `--verify` 断言没被手改。
4. **命名**（`ThemeNaming` 统一派生，不要各写各的）：
   `SurfaceBase` → CSS `--surface-base` / XAML `SurfaceBaseBrush`；`RadiusMedium` → `--radius-medium` / `RadiusMediumValue` + `RadiusMediumCorner`；
   `Space16` → `--space-16` / `Space16Value` + `Space16Margin`。
5. **间距 token 按值命名**（`Space16` 就是 16px），不按序号（旧的 `Space4` = 16px 已废弃）——
   序号命名让人必须查表才能知道值。

---

## 二、配色

### 2.1 中性色：只从 grey ramp 取

| 用途 | token | 官方 alias | 浅 | 深 |
|---|---|---|---|---|
| 页面 / 窗口底 | `SurfaceBase` / `SurfaceWindow` | `colorNeutralBackground1` | white | grey16 |
| 低一层 | `SurfaceSecondary` | `colorNeutralBackground2` | grey98 | grey12 |
| 更低一层 | `SurfaceTertiary` | `colorNeutralBackground3` | grey96 | grey8 |
| 卡片 | `SurfaceCard` | `colorNeutralCardBackground` | grey98 | grey20 |
| 浮层 | `SurfaceRaised` | `colorNeutralBackground1` | white | grey16 |
| 悬停 / 按下 / 选中 | `SubtleHover` / `SubtlePressed` / `SubtleSelected` | `colorSubtleBackgroundHover/Pressed/Selected` | grey96 / 88 / 92 | grey22 / 18 / 20 |
| 禁用底 | `SurfaceDisabled` | `colorNeutralBackgroundDisabled` | grey94 | grey8 |
| 模态遮罩 | `SurfaceOverlay` | `colorBackgroundOverlay` | blackAlpha50 | blackAlpha50 |

**层次模型**：深色下「卡片比页面亮」（grey20 on grey16），浅色下「卡片比页面略灰」（grey98 on white）+ 描边。
**不要**自造「越高层越亮」的梯度去覆盖官方分层。

### 2.2 文本 / 描边：各有状态档

- 文本：`TextPrimary`（fg1）/ `TextSecondary`（fg2）/ `TextTertiary`（fg3）/ `TextDisabled` / `TextOnBrand`。
  **浅色次要文字是 grey26（#424242），不是 grey38**——旧值浅了一档，已改。
- 描边：`StrokeDefault`（stroke1）/ `StrokeHover` / `StrokePressed` / `StrokeDivider`（stroke2）/
  `StrokeSubtle`（stroke3）/ `StrokeAccessible`（需要 3:1 的控件边界：复选框、开关轨道）/ `StrokeDisabled` / `StrokeOnBrand` / `StrokeAlpha`（材质表面上的发丝线）。

### 2.3 强调色：填充与文字分开

| 用途 | token | 官方 alias |
|---|---|---|
| 填充（主按钮 / 选中勾选 / 开关轨道） | `AccentBase` / `AccentHover` / `AccentPressed` | `colorBrandBackground` 三态 |
| 弱背景（选中项 / 提示块） | `AccentSubtle` | `colorBrandBackground2` |
| **文字 / 图标 / 焦点环** | `AccentForeground` | `colorBrandForeground1` |
| 填充之上的文字 | `OnAccent` | `colorNeutralForegroundOnBrand` |

- 运行时由 `ThemeService` 用**系统强调色**覆盖（读注册表调色板，字节序坑见 38 §十三）。
- 系统强调色是任意颜色、没有官方 ramp → 派生规则（`ThemeAccent.Derive`，纯逻辑有单测）：
  - 悬停 / 按下 = 朝**远离表面**的方向线性混合 8% / 16%（深色表面变亮、浅色表面变暗）。
    **不用 HSL**——高饱和色在 HSL 下会算出超出 0..255 的通道，强转 byte 回绕成怪色（已修，见 `ThemeAccentTests`）。
  - `AccentForeground` / `AccentForegroundOnGlass`：**保证 ≥4.5:1**（分别对表面色、对「玻璃压纯白壁纸」这个最坏情况）。
  - `OnAccent` 取黑 / 白中对比度更高者。
- **强调色不表达数据含义**（用户把系统主题调成橙色，界面语义不能跟着漂）。

### 2.4 状态色：前景 / 背景 / 描边三件套

`Danger*` / `Success*` / `Warning*` 各有 `Foreground1`（token 名就是 `Danger` / `Success` / `Warning`）、
`Bg`（Background1）、`BgStrong`（Background2）、`Border`（Border1），取值来自 cranberry / green / orange 色阶。
`Info` 不是 v9 状态色 → 用 blue 色阶（`colorPaletteBlueBackground3`），已登记。

### 2.5 副屏玻璃层与数据色板（扩展）

- 玻璃层：`GlassFill`（rgba(26,26,26,0.90)）+ `GlassStroke`（whiteAlpha20）+ `GlassStrokeHover`（whiteAlpha40）
  + `GlassHighlight`（whiteAlpha10）+ 模糊 `GlassBlur`（30px）+ 饱和度 `GlassSaturation`（×1.4）。
  **模糊只在换壁纸时烘焙一次**（`--card-backdrop` + `background-attachment: fixed`，docs/research/10 §1）：
  卡片**不许再写 `backdrop-filter`** —— 每卡一次模糊在 100 卡规模下会打满 GPU；
  关闭模糊 / `prefers-reduced-transparency` / 省电档 / 高对比度 时退化为半透明纯色。
  **为什么 token 玻璃层仍是 0.90**：实测 0.72 时次要文字压在纯白壁纸上只有 3.07:1（不达 4.5）；
  玻璃感靠**模糊 + 描边 + 高光**，不靠透明度。用户默认卡片外观（见下）把不透明度降到 76% 时
  **同时默认开启智能卡片底色**（文字 / 描边极性按实际合成背景适配、保证 ≥4.5:1），
  所以「玻璃压纯白壁纸」对比度单测守的仍是 0.90 基础 token（`ThemeTokensTests`）。
  **全局卡片外观**（设置 → 外观 → 副屏仪表盘；2026-12-16 用户要求）：
  底版不透明度（**0%–100%**，默认 76%；0 = 完全透明）、模糊程度（0–60px，默认 30px，0 = 关闭）、
  是否显示外框线（默认开）、**智能卡片底色**（默认开，从当前壁纸取色派生玻璃色调 + 文字 / 描边适配，
  详见 [45](45-smart-card-color.md) 与 [47](47-default-dashboard.md)）。
  由宿主 `ThemeService` 随 `theme.json` 下发（`card.fill` 取 `GlassFillValue` 的 RGB + 用户不透明度，
  另带 `opacity` / `smart`）；页面写 `--glass-fill` / `--card-tint` / `--glass-blur` 并切换
  `body.sm-no-card-border`；模糊改动后 `CardBackdrop` 用新半径重烤一次（仍是一张图，不回到每卡模糊）。
  智能底色开启时，`--text-primary` / `--text-secondary` / `--text-tertiary` / `--glass-stroke*` /
  `--glass-highlight` / `--glass-text-shadow` 由前端按壁纸取色结果运行时覆盖（并中继进插件 iframe），
  对比度保证 ≥4.5:1；关闭后移除覆盖、回到 tokens.css 默认值。
  不透明度 < 70% 时额外加文字阴影（与智能底色无关），0% 时不至于完全看不清。
  两个滑块最小调整量都是 1（1% / 1px）；卡片区提供「恢复默认」一键拨回 76% / 30px / 显示 / 智能底色开
  （默认值唯一来源 `CardAppearance.Defaults`，页面只读它）。关掉外框线时除透明描边外，还去掉顶部高光与投影
  （只去描边时投影 + 高光仍会画出边缘，肉眼看不出开关差别）。
  基础 token 玻璃层仍须通过「玻璃压纯白壁纸」对比度单测；用户主动调低不透明度（含 0%）是用户的选择。
  已有设置文件里保存的外观字段不会被新默认迁移（只在全新安装 / 恢复默认时写入新值）。
- 数据色板（语义 =「哪一路指标」，不随主题变）：`DataCpu`（blue tint30）/ `DataMem`（marigold tint30）/
  `DataGpu`（seafoam tint30）/ `DataHot`（red tint30）。
- 品牌色（插件 manifest 的 `theme.providers`）优先级最高，**不被主题覆盖**；与强调色撞色时品牌色优先。

---

## 三、排版（Windows 字阶）

| 档位 | 字号 / 行高 | 字重 | 用在哪 |
|---|---|---|---|
| Caption | 12 / 16 | Regular | 说明、meta、弱提示 |
| Body | 14 / 20 | Regular | **默认正文**、控件文字 |
| Body Strong | 14 / 20 | Semibold | 分组标题、设置行标题、卡片标题 |
| Body large | 18 / 24 | Regular | 引导正文、副屏引言 |
| Subtitle | 20 / 28 | Semibold | 页头标题、对话框标题、副屏读数（小） |
| Title | 28 / 36 | Semibold | 欢迎页标题 |
| Large Title | 40 / 52 | Regular/Semibold | 副屏读数 |
| Display | 68 / 92 | Regular | 副屏大读数（时钟） |

规则：

- **层级靠字号 + 字重，不靠颜色**；颜色只用来表达「主 / 次 / 弱」三级。
- **不写 10px**（Windows 字阶最小 12）；**不写 16px**（官方 Windows ramp 没有这一档）。
- 隐式 `TextBlock` 样式只设字体与字号，**不设 `LineHeight`**（会裁掉单独放大字号的文本块）；
  需要精确行高的样式自己成对设 `FontSize` + `LineHeight`。
- 句首大写（sentence case），不用全大写。
- 副屏是**远看**的屏：正文最小 14，小字 12；读数走 Large Title / Display。

---

## 四、图标

1. **宿主 chrome 一律用 Segoe Fluent Icons 单色字形**（Win10 回退 Segoe MDL2 Assets）。
   尺寸只有四档：`IconSizeSmall` 12（仅传达信息）/ `IconSize` 16（导航、列表、按钮内）/
   `IconSizeLarge` 20 / `IconSizeXLarge` 24。**不画 Path、不写 `✓` / `×` / `＋` 这类字符当图标。**
2. **码位必须渲染验证后登记**到 `tools/design/icon-glyphs.json`（豆腐块只有肉眼能发现）。
   已验证清单（2026-12）：`E70D` `E70F` `E710` `E711` `E713` `E71D` `E739` `E73A` `E73E` `E74D` `E762` `E76B` `E76C` `E787` `E790`
   `E7BA` `E7F4` `E80F` `E814` `E823` `E897` `E8A9` `E8B9` `E8BD` `E8F1` `E916` `E917` `E946` `E9D2` `E9D9` `E706` `E708` `E82F`（灯泡，2026-12-13 渲染验证）。
3. **插件图标**：manifest 的 `iconGlyph`（四位十六进制码位）是宿主 chrome 的首选；
   `icon`（emoji）只作为老插件的兼容回退。**宿主 chrome 里不混排 emoji**。
   插件**内容区**可以用 emoji（如天气状况），但那属于插件自己的表达。
4. **托盘图标**：形状 = 应用图标同一套轮廓的**单色版**（两块屏 + 副屏笑脸，无底板；
   小尺寸同样降档：16px 只留笑弧 + 1 条横条）。几何在 Core 的 `Core/Tray/TrayIconShape.cs`（纯逻辑，有单测），
   `App/Tray/TrayIconRenderer.cs` 把它栅格化成**跟随主题 / 强调色**的图标（空闲 = 中性文本色，
   接管 = 强调色，**两态同形**）；静态 `tray*.ico` 只是渲染失败时的回退，由
   `tools/gen-tray-icon.ps1`（→ `ScreenMate.App.exe --tray-icon-ico`）从**同一个渲染器**导出（回退图标必须同形）。
   **不许用 `Icon.FromHandle(bitmap.GetHicon())`**（句柄泄漏，见 28）。
   预览目检用 `--tray-icon-preview`（16/20/24/32 两态 + 浅/深底对照图）。
5. **应用图标**：`assets/app.ico` 由 `tools/make-icons.ps1` 生成（2026-12-10 定稿换新）。
   造型 = **两块屏叠放**：主屏在左下（白底 + 三条横条），副屏在右上、向外倾斜 10°、露出大半，
   里面是一个线条笑脸（屏幕助手）；**无底板**。三条硬规矩：
   ① **小尺寸必须用专用简化版**（16 / 24 / 32）：完整版直接缩小会糊成一团，这三档去掉阴影 / 渐变 / 高光、
      横条减量、笑脸放大加粗（16px 只留一条笑弧）—— 改图标时别只改完整版；
   ② **颜色只从 `Core/Themes/ThemeRamps.cs` 读**（脚本运行时解析 brand / grey 色阶，脚本里不写十六进制）；
   ③ **笑脸位置是算出来的**（副屏露出区域里的最大内切圆，圆心到上缘 / 右缘 / 主屏圆角等距）——
      改了几何就重新求解，别手摆。
   生成链路：无头 Edge / Chrome 把 SVG 栅格化成带 alpha 的 PNG → 内存里拼 DIB 帧
   （BGRA + **按 alpha 生成的 1 位 AND 掩码**，兼容不认 alpha 的老渲染器）→ 写 `assets/app.ico`。
   `-Preview <目录>` 额外输出各帧 PNG 与浅 / 深底对照图，**改完必须目检**（16/24/32 看像素级）。
   ⚠️ **这套几何有两处实现**（应用图标的 SVG 在 `tools/make-icons.ps1`、托盘形状在 `Core/Tray/TrayIconShape.cs`）——
   **改几何两处一起改**，改完跑 `--tray-icon-preview` 对着看一致性；单测（`TrayIconShapeTests`）只兜托盘那半边的结构不变式。
6. 图标颜色：默认 `TextSecondary`；选中 / 强调用 `AccentForeground`；**不给 system icon 上彩色**。
7. **图标与文字并排时必须光学对齐**（2026-12-11 实测后新增）：Segoe Fluent Icons 的字形坐在自己的行盒里，
   **墨迹中心比同排的 14px 正文高约 0.75 DIP**（96 / 192dpi 实测一致）→ 各自 `VerticalAlignment=Center`
   会让图标看起来「浮」在文字上方。
   做法：给图标列的字形加**光学对齐补偿外边距**（上边距 → 居中的块被顶下来一半），
   补偿后两者的墨迹中心重合（残差 ≤ 0.06 DIP）。
   补偿值是**实测值**，不是设计值：托盘菜单用 `TrayMenuIconOpticalMarginThickness`（16px 字形）/ 
   `TrayMenuCheckOpticalMarginThickness`（12px 对勾）/ `TrayMenuArrowOpticalMarginThickness`（12px 子菜单箭头）。
   **换字形、换字号、换字体都要重量**（离屏渲染量墨迹中心，别靠肉眼估）。

---

## 五、间距 / 圆角 / 描边

- 间距只用官方 ramp：`2 4 6 8 10 12 16 20 24 28 32 36 40 48 52 56`（+ 0）。
  页面里**可以写字面量，但只能写 ramp 里的值**；能复用 token / 组合 Thickness 的就用 token。
- 圆角：`RadiusSmall` 2 / `RadiusMedium` 4（控件）/ `RadiusLarge` 6 / `RadiusXLarge` 8（卡片、浮层）/
  `RadiusCard` 12（副屏大卡片 = 官方 2XLarge）/ `RadiusCircular`（**只给 Web/CSS 用**）。
- **WPF 的 Border 不许用 `RadiusCircular`（10000）**：官方 `borderRadiusCircular` 在浏览器里会夹到半高，
  WPF 却按 10000 的半径画弧 → 开关轨道变成**椭圆**（2026-12-10 真机目检）。
  药丸 / 正圆用「半高」圆角资源：`ToggleTrackCorner`（= 轨道高 / 2）、`ToggleThumbCorner`（= 滑块 / 2），
  由度量 token 派生、不手写数值；设计门禁会扫这条。
- 描边宽度：`StrokeWidthThin` 1 / `StrokeWidthThick` 2 / `StrokeWidthThicker` 3。
- 控件宽度只有三档：输入 / 下拉 `InputWidth` 260、短输入 `InputWidthNarrow` 160、**按钮按内容**（不写固定宽度）。
- **滚动条**（2026-12-10 实测）：滑块**定宽居中**（静止 `ScrollThumbWidth` 4 / 悬停 `ScrollThumbHoverWidth` 8），
  不靠「轨道宽 − Margin」—— ScrollViewer 的默认模板给竖直滚动条写死
  `Width = SystemParameters.VerticalScrollBarWidth`（17，**本地值压过样式**），实测靠 Margin 算出来的滑块粗一倍；
  轨道宽度用 `MaxWidth` 兜底夹回 token。静止色用**半透明** `ScrollThumbRest`：
  窗口底色是 Mica（会采样到壁纸），不透明灰会和底色撞成同色 → 实测整条看不见。

---

## 六、材质与层次

| 层 | 做法 |
|---|---|
| 主窗口（设置 / 欢迎） | Mica（`DWMWA_SYSTEMBACKDROP_TYPE`）+ 圆角 + 深色标题栏；**必须看 HRESULT**，失败降级实心；**禁止 `AllowsTransparency`** |
| 窗口表面 | 资源 `SurfaceWindowBrush`（材质生效时半透明，否则实心）——**不要一次性改根容器 Background**（断 DynamicResource → 主题切换后停在旧色） |
| 卡片 | `SurfaceCard` + 1px 描边；**Windows 用描边代替 key shadow 抬起卡片** |
| 浮层（下拉 / 提示） | `SurfaceRaised` + 描边 + 阴影（`Shadow16` / `Shadow8` 的近似：WPF 只有单层 `DropShadowEffect`） |
| 对话框 | 独立窗口（DWM 阴影 / 圆角自动有） |
| 副屏卡片 | 深色玻璃层：**预烤模糊纹理**（非每卡 `backdrop-filter`，docs/research/10）+ 描边 + 顶部高光；设置项「卡片背景模糊」可关；`prefers-reduced-transparency` / 省电档自动关；`::after` 承接光效（`--sm-light-*`）；卡片是 `inline-size` 容器，紧凑卡片（< 10em = 160px）隐藏卡片头 |

**阴影只留给浮层**；卡片靠描边。官方阴影是 key + ambient 双层（`Shadow2/4/8/16/28/64`），
WPF 侧没有对应能力时用单层近似并在注释里说明；**阴影色走 token `Shadow`**（产物额外给一份
`ShadowColor` 的 `Color` 资源 —— `DropShadowEffect.Color` 要的是 `Color`，给画刷它不收）。

---

## 七、组件清单（只有这些；新组件先写进本节再写代码）

宿主 chrome（`App/Themes/Controls.xaml`）：

- 文本：`SectionHeaderStyle`（Body Strong）、`SettingTitleStyle`、`SettingDescriptionStyle`（Caption）、`HintTextStyle`
- 容器：`SettingCardStyle`（卡片）、`SettingRow`（标题 + 说明在左、控件在右；
  可选 `LeadingContent` 前置图标 / 徽标、可选 `Meta` 标题右侧弱信息）、`PluginHeader`（插件页头：徽标 + 名称 + 元信息）
- 按钮：默认（描边 + 中性悬停）、`AccentButtonStyle`（强调色填充）、`DangerButtonStyle`（只改文字色）、
  `LinkButtonStyle`（文字链接：强调色文字、无底无框、悬停中性底、双层焦点环；用于「国内控制台」这类次要入口）
- 表单：`TextBox` / `PasswordBox` / `ComboBox`（自绘模板）/ `CheckBox` / `ToggleSwitchStyle`（二元设置用开关）/
  `Slider`（自绘 Fluent 横向滑块：4 高轨道 + 20 圆形滑块 + 双层焦点环；用于需要连续调节的数值，如卡片不透明度 / 模糊程度）
- 列表：`ListBox` / `ComboBoxItem` / 导航项 `NavItemStyle`（36 高、圆角 4、选中竖条）。
  设置窗口导航是**扁平**的（2026-12-10）：插件不折叠成树状子项 ——「插件」是列表页，
  点条目**下钻**进各插件的独立设置页（Windows 11 式层级；下钻页高亮父项「插件」，
  标题上方有返回按钮；导航分组样式 `NavGroupStyle` 已随之移除）。
- 折叠区：`DetailsExpander`（**技术细节** —— 默认收起的补充说明；2026-12-12 用户要求：
  页面主体只留「这个设置是干什么的」一句话摘要，复杂的原理 / 取舍 / 例外一律收进折叠区）。
  形态 = 标题行（`E70D` 下箭头，展开时旋转 180°）+ 缩进一级的说明区；
  标题行本身是按钮（有悬停底色 + 双层焦点环），键盘可达。
- 密钥列表（`secrets`，2026-12-19 重做）：**只列已配置或本次从下拉框添加的密钥**（单密钥插件始终显示，不出下拉框）；
  没用到的不占位置 —— 其余收在「添加密钥」`SettingRow` 的 `ComboBox` 里（占位项「选择要添加的密钥…」，选后立即出现新横条并聚焦输入框）。
  一条密钥 = 一根横条（`SurfaceRaised` + `StrokeSubtle` + 圆角 12）：名称（`SettingTitleStyle`）+ 状态（`SettingMetaStyle`，「已配置」/「未配置」）
  + Key 输入（`PasswordBox` 260 + 「显示」开关）+ 说明 caption（`description`）
  + 控制台入口（`LinkButtonStyle`）+ 「测试连接」+ 「清除 / 移除」（未配置的临时行叫「移除」，只藏不调清除；已配置的叫「清除」，删除成功才从列表消失）。
  操作反馈（测试结果 / 打开控制台 / 删除失败）显示在该条的提示行上，有内容才出现（不许常驻）。
  下方这一条在无可见密钥时显示空提示（`HintTextStyle`）。
- 地点列表（`places` 设置类型）：`PlaceListEditor`（标题 + 说明 + 条目列表 + `添加地点` 内联搜索）。
  条目行 = 名称（+ 次要说明：自动定位写「按当前网络位置」，地点写省/市）+ 右侧移除按钮（`E711`）；
  搜索面板 = 输入框 + 候选列表（主行名称、次行地区）+ 状态提示（最少 2 字 / 搜索中 / 没有结果 / 网络关闭）；
  状态类视觉用离散 Setter，候选列表键盘可达（上下选择、Enter 确认、Esc 关闭）。
- 其它：`Separator` / `ProgressBar` / `ScrollBar` / `ToolTip` / `ContentDialog`（主题化对话框）
- 空状态：`EmptyState`（图标 + 标题 + 说明 + 可选动作；整体居中；
  图标 = `IconSizeXLarge` 24 + `TextTertiary`，标题 = Body Strong，说明 = Caption + `TextSecondary`）。
  **不许只放一句话**（场景 / 定时 / 插件列表为空时都要用它）。
- 插件标识：`PluginBadge`（**唯一**的插件图标渲染方式）
- 托盘菜单：`FluentTrayMenu` + `TrayMenuItem`（圆角 8 + 描边 + 阴影；图标 / 对勾 / 子菜单箭头全是字形；
  悬停 100ms、进场 150ms；键盘上下 / 左右 / Home / End / Enter / Esc）。
  **内容只有一份**：`Core/Tray/TrayMenuBuilder`（纯逻辑，有单测）；WPF 菜单与 WinForms 回退菜单都只是它的画法。
  **菜单只留日常动作**（2026-12-13）：托管应用 / 导入插件 / 内容预设 / 日志 / 开发模式都不进菜单（设置里都有）；
  现在只剩 刷新副屏 / 编辑布局 / 托管模式 / 选择副屏 / ─── / 设置 / 退出（设置紧挨退出上方）。
  开关类条目（托管模式）用**复选框字形**（空框 `E739` = 未启用、打勾框 `E73A` = 已启用，
  文字不带「（已启用）」这类状态后缀）；单选类（选择副屏）沿用对勾替换图标位；
  WinForms 回退画法用平台原生对勾（不带图标列）。
  **文案规范**：条目文字一律 **2~4 字**、不加省略号、不加状态后缀 —— 菜单是「扫一眼就要找到入口」的地方，
  长的句子既占宽又读不出重点（`重新加载副屏内容` → `刷新副屏`、`打开日志目录` → `打开日志`、
  `编辑副屏布局` → `编辑布局`）；`TrayMenuBuilderTests.TopLevelTextsStayShortAndEvenlySized` 盯着这条。
  设置项「Fluent 托盘菜单」可关掉回到系统菜单；弹出失败也会自动回退。
  **菜单面板不描边**（2026-12-12 用户要求）：1px 浅灰细线在截图 / 缩放里会被锯齿成「虚线」，
  观感不干净；Win11 的 Fluent 菜单也是「圆角 + 阴影」没有描边 → 面板只留填充 + 圆角，
  边缘交给阴影。抓帧工具：`tools\regression\tray-context-menu-check.ps1 -Frames 40`
  （连拍菜单弹出后的每一帧；排查渲染瑕疵时用）。

副屏（`src/frontend/css/dashboard.css`）：

- 卡片外壳：`.plugin`（玻璃层）+ `.plugin-head`（**宿主渲染**的图标 + 标题）+ `.plugin-body`（插件内容）。
  **内容比卡片矮时滚动、不裁切**（自由布局里卡片高度是用户定的）；滚动条自绘成 4px 细条，
  **不要写 `scrollbar-width` / `scrollbar-color`** —— Chromium 见到这两个标准属性就会忽略 `::-webkit-scrollbar` 自绘
  （2026-12-10 真机目检：写了之后卡片右侧冒出上下箭头）。
- 状态：`.plugin-state` / `.plugin-state.error`（宿主统一提供空 / 加载 / 错误态）
- 编辑器：`.sm-layout-bar`（工具条，按钮与 WPF 侧同源）、`.sm-resize`（透明 + 握把纹）、`.sm-card-remove`（卡片右上角圆形移除按钮，28×28，字形 `E711`，悬停切危险色，带双层焦点环）、`.sm-add-plugin-popover`（工具条右上方「添加插件」浮层，圆角 8 + 描边 + 阴影，列出已安装未启用插件，支持空状态与双层焦点环）、`.sm-guide-*`（参考线用玻璃上的强调色）。
  **缩放不允许小于内容高度**（渲染后量一次：头 + 内容自然高度 + 内边距 + 描边；拖拽 / 数值输入 / 等高都夹）；
  量的是**内容自然高度**（临时 `height: auto` 量整卡再恢复，一次手势一次），不是子元素当前 `offsetHeight`
  —— 内容根节点是 `flex: 1 1 auto` 会随卡片被拉高，照它量等于「最小高度 = 当前高度」（只能拖大、拖不回去，2026-12-16 真机修）；
  卡片 `.plugin` 必须 `isolation: isolate` 自成层叠上下文（`container-type` 已不再顺带建上下文 → 手柄等 z-index 元素会逃到别的卡上）。
  被撑高后顶出屏幕底边时整体上移。现有布局不改写 —— 只有你动手调那张卡片时才会被撑到内容高度。
- 徽标 chip：`.sm-size-badge`（拖拽时的尺寸提示，**`aria-hidden`**——读屏走数值面板）。形态：圆角 4、内边距 2/6、三级文字 + 1px 描边。
- **插件内容语法（2026-12-19，sysmon v2.1 / token-usage v2.1 起的统一做法）**：卡片玻璃层是唯一容器——
  插件内**不套小卡、不铺彩色渐变底**，分隔只用发丝线 `--stroke-alpha`；每个条目统一为「左标签 + 右大号读数
  （28/36 semibold、`tabular-nums`、右对齐）→ 线性条（细轨 + 数据色填充）→ 次读数（纯文本 + 间隔点，
  **不用 chip 底盒 / 彩色描边 pill**）」；数据色 / 品牌色只用于色点、条填充与趋势线；状态（告急 / 偏快 /
  从容 / 未连接…）用**文字 + tone 色**或几何关系表达，不靠彩色 chip。块内标签（如厂商套餐 `.tu-tag`）
  是纯文字 12px 三级文字（全大写 + 字距 0.04em），不做描边 chip。示范：[33](33-system-monitor-plugin.md) §七
  的「遥测车道」与 [12](12-token-usage-plugin.md) v2.1 的「配额账本」。
- 编辑器工具条：按钮只允许**文字**或**已渲染验证的字形**（撤销 `E7A7` / 重做 `E7A6`），
  **不许用 `▦` `🧲` `⇤` 这类字符当图标**；开关按钮带 `aria-pressed`，工具条 `role="toolbar"`。

**所有可聚焦控件必须有键盘焦点环**（双层：外圈 2px `AccentForeground` + 内圈 1px `FocusInner`；Web 侧 = `outline` + `box-shadow`）。

### 文案规范（设置页与通知气泡，2026-12-12 用户要求）

「说人话」不是可选项 —— 描述过长 = 用户读不完 = 关键信息被淹没。六条硬线：

1. **页标题下的描述只说「这一页管什么」**，一句话，不列举条目。
2. **行说明只说「这个设置是干什么的」**，不解释原理。原理 / 取舍 / 例外一律进 `DetailsExpander`（「技术细节」，默认收起）。
3. **状态提示（hint）一行说完**，且**不重复**上面的行说明（同一件事只说一次）。
4. **不甩术语**（MPO、DPAPI、逻辑像素、策略名…）：要么用一句人话替代，要么收进技术细节区。
5. **通知气泡（托盘 balloon）简短 + 一点人格感**：讲发生了什么，不讲机制
   （`副屏接上了，交给我。` / `副屏断开了，先回正常模式。`）；别写「已自动接管副屏」这种流水账；
   **气泡标题已经是产品名，正文里不要再说一遍**（`ScreenMate 已在运行，托盘图标就是它。` → `已经开着 —— 托盘图标就是我。`）。
6. **不许留过时信息**：改了页面名 / 功能名要同步改引用它的地方
   （曾经写过「在『显示与布局』里开启布局编辑」，而那一页早已改名为「显示」）。

---

## 八、动效

- 曲线只用官方：`EasingStandard`（`curveEasyEase`）、`EasingEasyEaseMax`、`EasingDecelerate`、`EasingAccelerate`。
- 时长只用官方档：`DurationUltraFast` 50 / `Faster` 100 / `Fast` 150 / `Normal` 200 / `Gentle` 250 / `Slow` 300 / `Slower` 400 / `UltraSlow` 500。
- 悬停 / 按下反馈 100–150ms；对话框进场 250ms；页面切换 300ms 淡入；**顶层导航用快速淡入，不做位移**。
- **必须尊重 `prefers-reduced-motion`**（前端）与系统「减少动态效果」（WPF 侧读 `SystemParameters.ClientAreaAnimation`）。
- 动效是**功能性的**（说明状态变化），不做纯装饰。

**WPF 侧落地（2026-12-10）**：

- 悬停 / 按下 / 焦点环 = **叠加层 Border + Opacity 动画**。**不对 Background 做颜色动画**：
  XAML 里的画刷是冻结的共享实例，颜色动画要么不生效、要么每个控件得各建一张画刷。
- **状态类视觉（选中底色 / 勾选 / 开关滑块位置）保持离散 Setter**，只有瞬时反馈才用动画：
  `Trigger.EnterActions` 不保证在模板首次应用时跑，靠动画到位会让「创建时就是开的」开关停在关的位置。
- 时长 / 曲线走**标记扩展** `{themes:MotionDuration Token=…}` / `{themes:MotionEasing Token=…}`
  （Storyboard 不是 DependencyObject，用不了 DynamicResource）；token 名写错 = 设置窗口打不开，
  由 `ThemeArtifactTests.MotionTokensReferencedFromXamlExist` 扫 XAML 兜住。
- 「减少动态效果」：`Motion` 读 `SystemParameters.ClientAreaAnimation`，关闭时返回 0 时长；
  `ThemeService` 在开关变化时**重载 `Controls.xaml`**（已解析进模板的时长不会自己变）。
- WPF 没有 `SplineEase` → 自己实现 `KeySplineEase`；官方 cubic-bezier 的解析在 Core 的 `ThemeEasing`（有单测）。
- 对话框进场 250ms（`ContentDialog` 的 `Loaded`）、页面切换 300ms（`SettingsWindow.ShowPage`）。

---

## 九、可访问性硬线

1. 正文 ≥ 4.5:1；大字与图形 ≥ 3:1 —— **包括玻璃层压在纯白 / 纯黑壁纸上的最坏情况**（单测覆盖全部文本 / 数据 / 状态色）。
2. 所有可聚焦控件有键盘焦点环（见 §七）。
3. 高对比度：**已实现**（2026-12-10）—— 每个颜色 token 在 `Core/Themes/ThemeHighContrastMap` 里登记一个
   **系统色角色**（Window / WindowText / Control / Highlight / HighlightText / GrayText），
   产物是生成的 `Tokens.HighContrast.xaml`（只引用 `SystemColors`，**不许有十六进制**）；
   单测断言「不许有漏登记的 token」。中性交互态（悬停 / 按下 / 选中）落在 `Control` 而不是 `Highlight` ——
   我们的模板只换底色、不换文字色，底色变 Highlight 而文字还是 WindowText 可能直接看不清。
   未验：用户在系统里选的具体高对比度主题配色（只验了 `SCREENMATE_FORCE_HIGH_CONTRAST=1` 强制分支）。
4. 文本缩放（Win11 文字大小）不支持 → 已知边界。
5. 图标必须有文本等价（导航项 `Header` 是字符串；图标按钮有 `aria-label` / `ToolTip`）。
   副屏侧：卡片 `role="group"` + `aria-label`（插件名），卡片头图标 `aria-hidden`，
   状态块 `role="status"`，尺寸徽标 `aria-hidden`（读屏走数值面板），数值输入有可访问名。
6. 副屏高对比度（2026-12-10）：`@media (forced-colors: active)` 下玻璃层退成系统色
   （`Canvas` / `CanvasText` / `Highlight`）并关掉模糊与阴影；`prefers-contrast: more` 下描边与次要文字提到主文字档。

---

## 十、门禁（都在 `tools/check.ps1`）

| 步骤 | 抓什么 |
|---|---|
| `ThemeTokensTests` | 取值不在官方 ramp 上 / 扩展没登记 / 对比度不达标 / 圆角间距时长跑到体系外 |
| `ThemeArtifactTests` | 产物与源头不一致（**手改产物**）/ XAML 引用了不存在的资源键 / 资源类型与属性不匹配 |
| `theme-gen --verify` | 同上（CI 侧再查一次，防本地漏跑生成器） |
| `tools/check-design.py` | 页面 / 样式里的颜色字面量（**含颜色名**，如 `Color="Black"`；`Transparent` 不算）；尺寸不在 ramp 上；manifest 的 `iconGlyph` 不在已验证清单里 |

---

## 十一、落地清单（2026-12-10 实施）

| 项 | 位置 |
|---|---|
| 官方色阶表 | `Core/Themes/ThemeRamps.cs` |
| token 表（+ `Alias` + `Extensions`） | `Core/Themes/ThemeTokens.cs` |
| 强调色派生（色域安全 + 对比度兜底） | `Core/Themes/ThemeAccent.cs` |
| 产物生成器 / 命令行 | `Core/Themes/ThemeArtifactWriter.cs`、`tools/theme-gen` |
| 控件模板（焦点环、图标字形、去字面量） | `App/Themes/Controls.xaml` |
| 插件标识块 | `App/Settings/PluginBadge.cs` |
| 托盘图标渲染 | `Core/Tray/TrayIconShape.cs`（几何）+ `App/Tray/TrayIconRenderer.cs`（栅格化） |
| 应用图标生成 | `tools/make-icons.ps1`（无头 Edge 栅格化 SVG → DIB 帧）→ `assets/app.ico` |
| 副屏卡片头 / 玻璃层 / 工具条 | `src/frontend/js/dashboard.js`、`src/frontend/css/dashboard.css` |
| 内置 / 模板插件的 token 化与 `iconGlyph` | `plugins/*`、`templates/plugin-template` |
| 设计门禁 | `tools/check-design.py`、`tools/design/icon-glyphs.json` |
| 高对比度映射 | `Core/Themes/ThemeHighContrast.cs`（+ `ThemeHighContrastTests`）→ 产物 `Tokens.HighContrast.xaml` |
| 动效取值 | `App/Themes/Motion.cs`（标记扩展）+ `Core/Themes/ThemeEasing.cs`（曲线解析） |
| 细滚动条 | `ScrollThumbWidth` / `ScrollThumbHoverWidth` / `ScrollThumbRest` token + `Controls.xaml` 的 ScrollBar 模板 |
| 托盘图标预览 | `App/Diagnostics/TrayIconPreview.cs`（`--tray-icon-preview [目录]`） |
| 静态托盘图标 | `tools/gen-tray-icon.ps1` → `ScreenMate.App.exe --tray-icon-ico`（与运行时同一个渲染器导出） |

---

## 十二、怎么加东西（流程）

- **加一个颜色**：先在官方 alias 表里找对应项 → 在 `ThemeTokens` 里加 token（引用 `ThemeRamps` + 写 `Alias`）
  → 跑 `theme-gen --write` → 跑 `check.ps1`。官方没有 → 登记到 `Extensions` 并写理由。
- **加一个图标**：先渲染成图片肉眼确认 → 登记到 `tools/design/icon-glyphs.json` → 再用。
- **加一个组件**：先在本文件 §七 写清它的形态与状态 → 再写模板 → 补焦点环 → 跑设计门禁。
- **改一个已有取值**：先改本文件（如果它被写死了），再改代码 —— 规范先行。

---

## 十三、相关文档

- `docs/design/38-fluent-visual-language.md` —— 第一轮 token 化的过程与实锤知识（`SPI_GETACCENTCOLOR` 不存在、画刷冻结、`FontWeight` 资源类型、TextBlock 默认前景）
- `docs/design/39-visual-audit-and-refresh.md` —— 设置窗口结构重做的过程（SettingsCard / 行基元 / 控件模板的坑）
- `docs/design/02-plugin-api-v1.md` —— 插件契约（`iconGlyph`、卡片头由宿主渲染）
- `docs/design/48-cockpit-skin.md` —— 官方皮肤「舷窗」（驾驶舱模式）的皮肤契约与克制视觉语言（不新增 token，复用 `--info` 与现有字阶）
- `docs/design/29-tray-tooltip-fallback.md` —— 托盘 tooltip 为什么做不到 Fluent
- `docs/design/28-gdi-object-leak.md` —— GDI 纪律（托盘图标渲染器为什么要绕开 `GetHicon`）
