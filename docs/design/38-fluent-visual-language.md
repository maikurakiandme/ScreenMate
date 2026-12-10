# 38 Fluent 视觉语言：只做「设计语言统一」，不做框架迁移

> **本文件是过程记录**：「现在必须怎么做」以 [40 Fluent 设计规范](40-fluent-design-standard.md) 为准。
> 下面的实锤知识（§十三）仍然有效，别删。


> 结论先行：
> ① **能支持 Fluent，但必须分层回答**——微软官方的 Fluent 只有两条落地路径：
>    Windows 桌面 = **WinUI 3**（WPF 不支持）、Web = **Fluent 2 token / Web Components**。
>    ScreenMate 是三明治：**托盘 = WinForms、设置 = WPF、仪表盘与插件 = WebView2 里的 Web**，
>    所以「支持 Fluent」在不同表层含义完全不同、成本差 3 个数量级。
> ② **本方案只做「Fluent 2 风格的视觉语言统一」（token 化 + Win11 材质），
>    不做 WinUI 3 迁移、不引 WPF-UI、不碰托盘层。**（理由见 §二）
> ③ **深浅色跟随系统只作用于设置窗口 / 欢迎窗口；副屏仪表盘恒定为深色玻璃层。**
>    这是从项目事实推出的，不是照搬 Fluent：7 个内置插件的样式全部按「白字叠在壁纸上」写
>    （35 处硬编码颜色），跟随浅色 = 7 个插件全改，而副屏本来就需要对任意壁纸都可读。
> ④ **改造量比预想的小得多**（实测统计）：XAML 全项目只有 **6 处**硬编码颜色，
>    仪表盘 CSS 只有 **24 处**颜色、**0 个**颜色型 CSS 变量 → token 化的机械工作量约 1 天。
> ⑤ **真正的成本不在样式，在回归网**：App 层（WPF）没有任何自动化测试，
>    → token 定义本身必须下沉到 Core 做成可单测的纯数据（§六），UI 只做胶水。
> ⑥ 落地顺序：**本篇（定案）→ 样板页（一个设置页 + 一个仪表盘卡片）→ 铺开 → Win11 材质**，
>    每一段都可单独中止。

状态：**已实施（2026-12-09）**。实施中发现了三处「设计时以为是这样、实际不是」的实锤知识（§十三），
其中一处（系统强调色的取法）推翻了 §4.2 的原始写法。

---

## 一、范围：哪几个表层做、哪几个不做

| 表层 | 技术栈 | 现状 | 本方案 | 理由 |
|---|---|---|---|---|
| **仪表盘容器 + 插件卡片外壳** | WebView2 / Web | `dashboard.css` 348 行，24 处硬编码色，0 个颜色变量 | ✅ **做** | 用户每天盯着这块；token 化成本最低、收益最高 |
| **插件内部样式** | Web | 7 个内置插件各自 `style.css`，35 处硬编码色 | ⚠️ **只给变量、不强制** | 插件是第三方生态（见 `docs/design/02`），宿主无权规定插件内部配色 |
| **设置窗口 + 欢迎窗口** | WPF | 11 个 XAML，6 处硬编码色，默认控件样式 | ✅ **做（浅色+深色两套）** | 宿主 chrome，用户对「像不像 Win11」的感知主要来自这里 |
| **副屏容器窗口** | WPF | 19 行 XAML，全屏无边框 | ➖ **不动** | 全屏无边框，材质与圆角没有承载面 |
| **托盘图标** | WinForms / 静态 `.ico` | `assets/tray.ico` + `tray-active.ico` | ➖ **只谈不改** | `.ico` 是静态资源，无法跟随主题；Fluent 图标风格要重绘两套位图，收益低 |
| **托盘 tooltip** | 系统渲染 | 纯文本，127 字符预算 | ❌ **做不到** | 系统 tooltip 不渲染颜色与 emoji（`docs/design/29` 已定案）；Fluent 影响不到 |
| **托盘右键菜单** | WinForms `ToolStrip` | v1.7.1→v1.8.3 事故集中区 | ❌ **不动** | Fluent 收益 ≈ 0；且自绘浮窗 / 菜单的历史事故多（`docs/archive/25` 战报） |

**一句话**：做「仪表盘 + 设置窗口」两块宿主 chrome 的 token 化与 Win11 材质，其余一律不动。

## 二、为什么不选另外两条路

### 2.1 迁 WinUI 3（真正的原生 Fluent）——不划算

| 维度 | 现状 vs 迁移代价 |
|---|---|
| 覆盖范围 | WinUI 3 只解决「设置窗口长什么样」，**托盘与仪表盘都不解决** |
| 迁移面 | 重写设置窗口 9 页 + 欢迎窗 + 容器窗口，全部是**无自动化测试覆盖**的代码（AGENTS：写在 `UserControl` 里的逻辑等于没有回归网，v1.2.0 的「设置保存崩溃」就是这么漏的） |
| 技术栈一致性 | 现在 WinForms 托盘 + WPF + WebView2 的混用形态**本身没有问题**，WinUI 3 反而要求全栈统一 → 会被迫把托盘也换掉 → 触碰 v1.9.0 刚回退回来的托盘实现 |

**收益（看起来像 Win11）远小于代价（重写无测试网的 UI 层）。**

### 2.2 引 WPF-UI 4.3.0（社区 Fluent 库，MIT，活跃维护）——先不做

它能一键拿到 Mica、Win11 控件外观、主题切换。但：

- 它**全局改写** `Button / CheckBox / TreeView` 默认样式 → 与现有手写 XAML 混用容易互相覆盖；
- 它的 `Navigation` 控件与我们已有的「分类 + 每插件一子项」左侧树**职责重复**；
- 它要求 WPF 侧整体走它的控件体系 → 又是**大面积 UI 改动**，而收益（控件外观）我们用 token 也能拿到 80%；
- **引入新依赖按 AGENTS 需先问用户**，且它会长期绑定我们的视觉自由度。

**结论**：token 化（零依赖）拿 80% 效果；若铺开后仍不满意，再评估引库（那时也只影响设置窗口，不牵连仪表盘）。

### 2.3 引 `@fluentui/web-components`（Fluent 2 官方 Web 组件）——先不做

仪表盘是 Web，技术上完全可用。但：

- 它是 **npm 包 + 构建链**（FAST Element / TypeScript），而本项目前端是**零构建的静态资源**，直接 `Content Include="..\frontend\**\*"` 拷进 `web\`（见 `ScreenMate.App.csproj`）；
- 引它 = 给发布流水线加 node 构建步骤（CI 现在没有）；
- 我们要的只是 **token**，不是那套组件 → **手写 `tokens.css` 即可，成本差一个数量级**。

> 若将来插件生态需要标准控件，Fluent 2 Web Components 值得重新评估（届时是**插件作者自选**，不是宿主强制）。

## 三、设计 token 表（骨架）

**单一来源**：token 定义放在 `ScreenMate.Core`（纯数据），生成 / 校验 CSS 与 XAML（§六）。

### 3.1 颜色（语义层，取 Fluent 2 语义，值取 Fluent UI v9 近似值）

| 语义 token | 浅色 | 深色 | 用途 |
|---|---|---|---|
| `surface-base` | `#FAFAFA` | `#202020` | 窗口底 / 侧栏 |
| `surface-secondary` | `#F3F3F3` | `#272727` | 内容区分层 |
| `surface-tertiary` | `#EEEEEE` | `#2C2C2C` | 卡片 / 输入框 |
| `layer-acrylic` | `rgba(255,255,255,0.72)` + 背景模糊 | `rgba(32,32,32,0.72)` + 背景模糊 | 悬浮层（设置窗口材质） |
| `text-primary` | `#242424` | `#FFFFFF` | 主文本 |
| `text-secondary` | `#616161` | `#D6D6D6` | 次要说明 |
| `text-tertiary` | `#757575` | `#ADADAD` | 占位 / 弱提示 |
| `stroke-default` | `#D6D6D6` | `#525252` | 控件边框 |
| `stroke-divider` | `#E5E5E5` | `#3B3B3B` | 分隔线 |
| `accent-base` | 系统强调色（默认 `#0F6CBD`） | 系统强调色（默认 `#479EF5`） | 强调 / 选中 / 焦点环 |
| `accent-hover` / `accent-pressed` | 强调色 -8% / -16% 明度 | +8% / +16% 明度 | 按钮态 |
| `accent-subtle-bg` | `rgba(accent, 0.08)` | `rgba(accent, 0.16)` | 选中项底色 |
| `on-accent` | `#FFFFFF` | `#000000` | 强调色上的文字 |
| `danger` / `warning` / `success` | `#C42B1C` / `#9D5D00` / `#0F7B0F` | `#FF99A4` / `#FCE100` / `#6CCB5F` | 状态 |

> 实施时以 Fluent 2 官方 token 表为准校准，本表是**起点**而非终稿。

### 3.2 圆角 / 间距 / 字阶 / 阴影

| 类别 | 值 |
|---|---|
| 圆角 | `none 0` / `sm 2` / `md 4`（控件默认）/ `lg 8`（卡片）/ `full 999`（徽标、头像） |
| 间距 | `4 / 8 / 12 / 16 / 20 / 24 / 32`（现有 `grid` 的 `gap:16 / padding:24` 已符合） |
| 字阶 | `Caption2 10/14` · `Caption1 12/16` · `Body1 14/20`（默认）· `Body2 12/16` · `Subtitle2 16/22` · `Subtitle1 20/28` · `Title3 20/28` · `Title2 24/32` |
| 阴影 | `shadow2 0 1px 2px rgba(0,0,0,.14)` · `shadow4 0 2px 4px` · `shadow8 0 4px 8px`（卡片用）· `shadow16 0 8px 16px` · `shadow28 0 14px 28px rgba(0,0,0,.24)` |
| 动效 | `ease-standard cubic-bezier(.33,0,.67,1)` · 时长 `fast 100ms` / `normal 200ms` / `slow 300ms` |

**现状差距（一句话）**：`SettingsWindow` 的 `PageTitle` 是 `19px SemiBold`（Fluent 无此字阶）→ 归到 `Subtitle1 20/28`；
插件卡片圆角已是 `12px`（Fluent 卡片为 `8px`，但 12 在大屏副屏上更协调 → **允许保留 12 作为 `card-radius` 扩展 token**，不强行归正）。

## 四、深浅色策略

### 4.1 结论

| 表层 | 主题 | 理由 |
|---|---|---|
| 设置窗口 / 欢迎窗口 | **跟随系统**（可手动覆盖 light/dark） | 宿主 chrome，用户对 Win11 一致性的感知主要来自这里 |
| 仪表盘 / 插件卡片 | **恒定深色玻璃层**（不跟随系统） | 副屏是「壁纸之上」，深色层对任意壁纸都可读；7 个内置插件样式全部按深色写，跟随浅色 = 全量重写插件样式，收益却只有「符合规范」 |

> 这条**与 Fluent 2 的默认做法不同**（Fluent 建议全应用跟随），但 Fluent 2 的本质是**语义 token**，
> 不是「必须双主题」。本项目在**仪表盘侧只落地 dark 一套**，是把范围砍半的主动决策，不是偷懒。

### 4.2 跟随系统的实现约束（WebView2 侧读不到注册表）

- 深浅色探测只能在**宿主**做：
  读 `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize` 的 `AppsUseLightTheme`（DWORD）；
  或 `SystemParametersInfo(SPI_GETHIGHCONTRAST)` 判断高对比度（高对比度开启 → 强制跟随系统、禁用自定义配色）。
- 变更通知：宿主订阅 `WM_SETTINGCHANGE`（`"ImmersiveColorSet"` / `"WindowsThemeElement"`）→ 变更时重算。
- WebView2 页面**不能读注册表** → 必须由宿主通过**数据桥**推给页面（新增桥方法，例如 `ui.theme`），
  页面在 `<html>` 上切 `data-theme="light|dark"`。
- 强调色：宿主用 `SystemParametersInfo(SPI_GETACCENTCOLOR)` 取系统强调色（Win10 1709+），
  同样经桥推给页面（页面侧 `--accent-base` 由宿主注入，不在 CSS 里写死）。
- 宿主自用（设置窗口）：WPF 侧用 `SystemParameters` + `WM_SETTINGCHANGE` 钩子刷新 `ResourceDictionary`。
- **新增设置项**（`AppTheme`：`auto` / `light` / `dark`，默认 `auto`）→ 走既有**写时复制草稿**流程
  （`docs/design/31`）+ `SettingsMutator` 唯一写入口（`docs/design/32`），不新开旁路。

### 4.3 高对比度与「用户不许我动」

- 尊重系统高对比度：开启时不注入强调色覆盖，控件走系统默认色。
- 强调色**跟随系统 = 可被用户改**；因此品牌色（§五）绝不能被强调色覆盖。

## 五、品牌色 vs 系统强调色：三级优先级

项目已有「品牌色单一来源」= 插件 manifest 的 `theme.providers`（契约见 `docs/design/02`），
v1.7.1 已经因为「第二份手写定义」出过颜色不一致的事故（托盘渐变 vs 副屏纯色）。

**三级优先级（从高到低）**：

1. **插件品牌色**（`manifest.theme.providers[].accent / accentTo`）——数据语义色（MiniMax `#FF6452`、MiMo `#FB8147`），
   **只用于该插件自己的图表与卡片**，任何情况下不被主题覆盖。
2. **系统强调色**——宿主 chrome（设置窗口选中项、主按钮、焦点环、编辑把手、网格参考线）。
   注意参考线现在是粉色 `#ff4fd8`（`dashboard.css`）→ 改用强调色。
3. **中性色**——其余一切（背景、文本、描边）。

**规则**：
- 强调色**不得**用于表达任何数据含义（否则「用户把系统主题调成橙色」会让界面语义漂移）。
- 插件**可以**读取宿主注入的 `--accent-base`，但**不继承**（防止插件意外变成强调色主题）。
- 品牌色与强调色撞色时**品牌色优先**（数据可读性 > 视觉一致性）。
- **托盘 tooltip 不参与本节**（纯文本，画不出颜色，`docs/design/29`）。

## 六、回归策略：token 下沉 Core → 生成 / 校验 CSS 与 XAML

App 层无自动化测试 → **token 的定义与校验必须落在 Core**（测试项目只引用 Core/Content/Plugins，Core 可单测）。

```
src/ScreenMate.Core/Themes/
  ThemeTokens.cs      // token 表（纯数据：键 → 值/语义/对比度要求）
  ThemePalette.cs     // 浅色/深色两套取值
  ThemeContrast.cs    // 对比度计算（WCAG）+ 校验规则（纯函数，可单测）
```

落地方式（二选一，实施时定）：

| 方案 | 做法 | 优点 | 代价 |
|---|---|---|---|
| **S1 生成** | Core 定义 → 一个生成器产出 `tokens.css` 与 `Tokens.xaml` | 单一来源，不可能漂 | 引入生成步骤（可用 `dotnet run` 工具或 `tools/generate-theme.ps1`，CI 里校验「产物与源一致」） |
| **S2 校验** | 手写 `tokens.css` / `Tokens.xaml`，单测断言「两份产物都包含全部 key 且值与 Core 表一致」 | 无生成步骤，改动直白 | 需要手改两处，靠单测兜住漂移 |

**倾向 S2**（本项目偏好「无构建、产物直拷」；且 token 数量在百级，校验型单测足够）。

**必须有的单测**（Core 层，纯函数）：
1. token 表的键完备性（`tokens.css` 与 `Tokens.xaml` 覆盖全部 token，缺失即红）；
2. 两处产物与 Core 表的**值一致**（防漂移）；
3. **对比度断言**：每个 `text-*` 与其对应 `surface-*` 组合 ≥ 4.5:1（正文）/ ≥ 3:1（大字与图形）——
   这条能替我们抓出「深浅两套配错」这类肉眼难查的问题；
4. 圆角/间距的合法取值白名单。

## 七、Win11 材质（Mica / Acrylic）与 Win10 降级

**结论：材质是「加分项」，独立于 token 化，最后做；Win10 必须能跑。**

- Win32：`DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE=38, value, sizeof)`，
  value：`0=Auto / 1=None / 2=Mica(主窗口) / 3=Acrylic(弹出层) / 4=Tabbed`；
  圆角：`DWMWA_WINDOW_CORNER_PREFERENCE=33`（`2=Round`）；
  深色：`DWMWA_USE_IMMERSIVE_DARK_MODE=20`（BOOL）。
  → 落在 `src/ScreenMate.App/Interop/NativeMethods.Window.cs`（新 partial，**不新开目录**）。
- **版本门槛**：backdrop 需要 **Win11 22H2（build 22621+）**。当前 `app.manifest` 只声明
  `supportedOS = Windows 10` → **不抬最低版本**，改为**运行时探测 + 降级**：
  `DwmSetWindowAttribute` 返回 `E_INVALIDARG`（不支持该属性）→ 忽略，走纯色背景。
- **WPF 的两个硬约束**（踩过就省事）：
  1. **不能用 `AllowsTransparency=true`**（分层窗口不支持 DWM backdrop）→ 内容区背景要半透明，
     但**窗口本身不能是分层窗口**；
  2. WPF 默认背景不透明 → **Mica 透不出来** → 需要「窗口背景透明 + 根容器半透明」。
- **自定义标题栏 = 不做**（或列为高风险可选项）：自绘标题栏要自己实现拖拽、最小化/最大化/关闭、
  高 DPI 与键盘可达性 → 全是**无测试网**的交互代码，收益仅是「标题栏也是 Mica」。
  保留系统标题栏（Win11 下系统标题栏本身已是 Fluent 风格）→ 材质只作用于**内容区**。
- 副屏容器窗口（全屏无边框）**不套材质**（会与壁纸层打架，且容器要压满副屏、无边框）。

> 真机验证点（需实机，不能靠推断）：Win11 下 WPF 窗口是否默认带圆角；
> Mica 在最大化时会被系统压平为实色（这是 Windows 的既定行为，不是 bug）。

## 八、逐表层改造清单与风险

### 8.1 仪表盘（Web）

| 改动 | 文件 | 风险 |
|---|---|---|
| 新增 `tokens.css`（颜色/圆角/间距/字阶/阴影/动效的 CSS 变量，深色一套） | `src/frontend/css/tokens.css`（新） | 低（纯新增） |
| `dashboard.css` 的 24 处硬编码色 → 变量 | `src/frontend/css/dashboard.css` | 低；注意网格参考线 `#ff4fd8` → 强调色 |
| 插件卡片外壳：`border-radius 12 → var(--card-radius)`、阴影、描边 | 同上 | 低 |
| 宿主注入强调色（`--accent-base`）与主题标记 | `dashboard.js` + 桥 | 中：新增桥方法 → 改 `docs/design/02` 契约 |
| 内置插件 `style.css` 的 35 处硬编码色 → 尽量改用宿主变量 | `plugins/*/style.css` | 中：**插件样式是第三方生态的一部分**，只改内置 7 个，第三方不动 |

### 8.2 设置窗口 / 欢迎窗口（WPF）

| 改动 | 文件 | 风险 |
|---|---|---|
| 新增 `Themes/Tokens.xaml`（浅色 + 深色两套 `ResourceDictionary`） | `src/ScreenMate.App/Themes/Tokens.xaml`（新目录 → **落地时同步更新 AGENTS.md 目录树**） | 低 |
| 11 个 XAML 的 6 处硬编码色 + 默认控件样式（Button / CheckBox / TextBox / TreeView / Separator） | `src/ScreenMate.App/Settings/*.xaml`、`SettingsWindow.xaml`、`Windows/WelcomeWindow.xaml` | **中**：App 层无测试网 → 只能靠 `tools/smoke` + 人工 |
| 跟随系统深浅色（`SystemParameters` + `WM_SETTINGCHANGE` 钩子 + 动态换 ResourceDictionary） | 新增 `App/Themes/ThemeService.cs` | 中：WPF 资源字典热切换易踩「控件不刷新」 |
| 新增设置项 `AppTheme`（auto/light/dark） | `Core/Settings/AppSettings.cs` + 设置页 | 中：走 `SettingsMutator` + 草稿流程（`docs/design/31/32`） |

### 8.3 主要风险汇总

| 风险 | 后果 | 缓解 |
|---|---|---|
| App 层视觉改动无自动化回归 | 改坏了只有肉眼能发现 | token 定义下沉 Core + 对比度单测；UI 改动跑 `tools/smoke` + 人工核对清单 |
| 深浅色切换后控件不刷新 | 设置窗口半深半浅 | 先做**样板页**验证 ResourceDictionary 热切换，再铺开 |
| 副屏可读性 | 浅色壁纸上白字看不清 | 仪表盘恒定深色玻璃层；`text-primary` 用实色不用透明度叠色 |
| 强调色撞品牌色 | 界面语义漂移 | §五 三级优先级；品牌色优先 |
| Win10 材质调用失败 | 窗口背景异常 / 白板 | **必须查 HRESULT**，失败即降级纯色；`app.manifest` 不抬最低版本 |
| WPF 分层窗口 | Mica 失效 | 禁止 `AllowsTransparency=true` |
| 插件生态不一致 | 内置插件换了风格，第三方插件没换 | 宿主只提供变量、不强制；第三方插件保持自主 |

## 九、落地顺序（每一步都可单独中止）

| 阶段 | 内容 | 产出 | 中止条件 |
|---|---|---|---|
| **M1** | 本文档定案 | `docs/design/38` | — |
| **M2** | 样板：Core token 表 + 单测 + `tokens.css` + `Tokens.xaml` + 改造 `GeneralPage` 与一个仪表盘卡片 | 视觉样板（用户肉眼判） | 样板不满意 → **停在这里**，只保留 Core token 表 |
| **M3** | 铺开：仪表盘 CSS + 7 个内置插件样式 + 11 个 XAML + 深浅色跟随 | 统一视觉 | 回归不过 → 回退到 M2 范围 |
| **M4** | Win11 材质（Mica / 圆角）+ Win10 降级 | 「像 Win11」 | 无收益或 Win10 冒烟不过 → 丢弃 M4（纯增量，不影响 M2/M3） |

## 十、验证

- 统一入口：`powershell -NoProfile -ExecutionPolicy Bypass -File tools\check.ps1`（含编译 / 单测 / 格式 / 前端单测 / JS 语法 / 架构预算 / 链接检查）。
- 新增单测：token 完备性 / 两处产物一致 / 对比度达标 / 取值白名单（Core 层）。
- 前端单测：`node --test "tests/frontend/*.test.mjs"`。
- 界面冒烟（需本机桌面、不入 CI）：`tools\smoke\*.ps1` —— 设置窗口页面构造需扩展到 **深浅两套**各跑一遍。
- 真机：设置窗口（浅/深）+ 副屏仪表盘（真实壁纸上的可读性）+ 插件卡片；Win10 降级需一台 Win10 机器或虚拟机。
- 架构预算：新增文件不得让 App 层单文件超 600 行、`App.xaml.cs` 超 1600 行（`tools/check.ps1` 门禁）。

## 十一、明确不做

- **不做** WinUI 3 迁移。
- **不做** WPF-UI 等第三方 Fluent 依赖引入（除非 M3 完成后仍不满意，且届时单独评估）。
- **不做** Fluent 2 Web Components / npm 构建链引入。
- **不做** 托盘 tooltip / 右键菜单的 Fluent 化（系统渲染 + 历史事故区）。
- **不做** 自定义标题栏（自绘拖拽与窗口按钮，无测试网，收益低）。
- **不做** 副屏容器窗口的材质。
- **不做** 强制第三方插件采用宿主 token（保持插件生态自主）。

## 十二、相关文档

- `docs/design/02` —— 插件 API 契约（`theme.providers` 品牌色来源；新增桥方法需同步此文档）
- `docs/design/29` —— 托盘 tooltip 回退（为何托盘层做不到 Fluent）
- `docs/design/31` —— 设置保存走草稿（新增 `AppTheme` 设置项的落盘路径）
- `docs/design/32` —— 生效设置唯一写入口 `SettingsMutator`（主题变更的写入口）
- `docs/design/23` —— 布局编辑器（编辑把手 / 参考线的配色归属）
- `docs/design/37` —— 无接缝布局（副屏几何；材质与容器窗口无关）
- `docs/archive/25` —— 托盘自绘浮窗战报（为什么不动托盘菜单）

## 十三、实施记录（2026-12-09）

### 落地了什么

| 阶段 | 产出 | 位置 |
|---|---|---|
| 单一来源 | token 表 + 颜色/对比度/调色板解析（纯逻辑，全有单测） | `src/ScreenMate.Core/Themes/` |
| 产物 | Web 侧 CSS 变量 + WPF 侧资源字典（浅/深两套 + 度量） | `src/frontend/css/tokens.css`、`src/ScreenMate.App/Themes/*.xaml` |
| 产物一致性 | 单测断言「产物 == 源头」，改了源头忘了改产物会红 | `tests/…/ThemeArtifactTests.cs` |
| 仪表盘 | 24 处硬编码色 → token；卡片改成深色玻璃层 | `src/frontend/css/dashboard.css` |
| 内置插件 | 7 个 `style.css` 的中性色 → token（**数据色保留字面量**） | `plugins/*/style.css` |
| 宿主 chrome | 按钮/复选框/文本框/滚动条/分隔线的 Fluent 外观 + 11 个页面去字面量 | `src/ScreenMate.App/Themes/Controls.xaml`、`src/ScreenMate.App/Settings/*.xaml` |
| 深浅色 | 跟随系统（可强制）+「外观」页 + 主题切换时换资源字典 | `src/ScreenMate.App/Themes/ThemeService.cs`、`Settings/AppearancePage.xaml` |
| 强调色 | 跟随系统强调色，派生出悬停/按下/弱背景/反色文字 | `src/ScreenMate.Core/Themes/ThemeAccent.cs` |
| Win11 材质 | Mica + 圆角 + 深色标题栏，Win10 自动降级 | `src/ScreenMate.App/Themes/WindowBackdrop.cs`、`Interop/NativeMethods.Window.cs` |

### 三处实锤知识（设计与实现不一致的地方）

1. **`SPI_GETACCENTCOLOR` 这个 API 根本不存在。**
   §4.2 原写「用 `SystemParametersInfo(SPI_GETACCENTCOLOR)` 取系统强调色」——
   实际上 `0x2000` 是 `SPI_GETFOREGROUNDLOCKTIMEOUT`，拿它当颜色读会读到��个超时值。
   **正确做法**：读注册表 `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent\AccentPalette`
   （REG_BINARY，8 个 DWORD），**强调色在第 4 项（索引 3）**，且每个 DWORD 是
   **`0x00BBGGRR` 序（低字节是红）** —— 按 `#RRGGBB` 读会红蓝互换。
   调色板解析在 `ThemeAccentPalette`（纯函数、有单测）。
   顺带：想用官方 API 得走 WinRT 的 `UISettings`，那要求把工程改成 `net10.0-windows10.x` —— 不值得。
2. **WPF 的 XAML 编译器不认 `x:Double`。** 数值资源要用 `sys:Double`
   （`xmlns:sys="clr-namespace:System;assembly=mscorlib"`）。
3. **XAML 里定义的画刷是冻结的共享实例，改不了它的 `Color`。**
   运行时覆盖强调色只能**新建画刷放进顶层资源**（顶层优先于合并字典），不能就地改。
4. **`FontWeight` 属性只认 `FontWeight` 类型的资源。**
   把 `sys:Double` 的 `600` 用 `DynamicResource` 丢给 `FontWeight` → **启动就炸**
   （“600 不是属性 FontWeight 的有效值” → `XamlParseException` → 设置窗口打不开、进程退出）。
   原因：`DynamicResource` 给过去的是**装箱的 Double**，而 WPF 的 `TypeConverter` 只对**字符串**生效。
   → 字重资源要定义成 `<FontWeight x:Key="…">SemiBold</FontWeight>`。
   （这一条是 2026-12-09 真机事故：第一次实现后设置窗口直接打不开。）
5. **TextBlock 的默认 `Foreground` 是黑色**（不随主题变）。
   深色主题下必须给 `Window` 设 `Foreground="{DynamicResource TextPrimaryBrush}"`，
   否则页面上那些没写 `Foreground` 的标签在深底上是**看不见的**（真机肉眼才发现）。

### 真机验证（2026-12-09）

| 项 | 结果 |
|---|---|
| 深浅色跟随系统 | ✅ 系统深色 → 设置窗口与欢迎窗自动深色；强调色取到系统蓝 `#0078D4` |
| 「外观」页 | ✅ 导航树里在；深浅色三档可选 |
| 复选框 / 文本框 / 分隔线 / 标题栏 | ✅ 强调色勾选框、圆角输入框、深色标题栏（沉浸式深色） |
| 副屏仪表盘 | ✅ 7 个插件正常；卡片是深色玻璃层；数据色与品牌色不变 |
| 界面冒烟（三个脚本） | ✅ `settings-pages`（含新增的「外观」页）/ `settings-actions` / `plugin-examples` 全过，日志无 ERROR |
| 产物一致性单测 | ✅ 74 项（含 XAML 引用完整性 + 资源类型匹配） |

> 截图存档：`.pi/generated-fluent/`（不入版本库）。

### 与原设计的偏差

| 原设计 | 实际 | 原因 |
|---|---|---|
| 强调色跟随系统（用 `SPI_GETACCENTCOLOR`） | 改为读注册表调色板 | 那个 API 不存在（见上） |
| 「副屏卡片保持半透明玻璃 + 白字」 | 玻璃层 alpha 从 `0.06` 提到 **0.72** | 原值在浅色壁纸上白字几乎看不见；现在的 alpha 对纯白壁纸仍有 6.9:1 对比度（`ThemeTokensTests` 有断言） |
| 自定义标题栏「不做」 | 保持不做 | 只用系统标题栏 + DWM 深色属性 |

### 自动化能兜住什么、兜不住什么

- **兜得住**：token 完备性与一致性、深浅两套的文字对比度（WCAG AA）、
  玻璃层在纯白/纯黑壁纸上的可读性、材质计划的版本降级路径、系统调色板字节序。
- **兜不住**：控件模板的交互（滚动条能不能拖、复选框点得中不中）、Mica 在真机上的观感、
  深浅色切换时资源字典热切换的刷新 —— 这些只能靠 `tools/smoke` 与真机肉眼。