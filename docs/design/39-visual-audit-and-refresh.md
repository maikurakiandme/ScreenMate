# 39 界面视觉审查与整改方案（2026-12）

> **本文件是过程记录**：「现在必须怎么做」以 [40 Fluent 设计规范](40-fluent-design-standard.md) 为准。
> 控件模板的坑（§六）仍然有效，别删。


> 结论先行：
> ① 上一轮「Fluent 适配」（docs/design/38）实际只完成了 **token 源头 + 五个控件模板**。
> **页面层完全没跟上**：11 个设置页仍是「分隔线 + 标题 + 各自为政的 Grid」，
> `Metrics.xaml` 里的间距 / 字阶 token 几乎没被引用（页面里全是字面量 Margin / Width / FontSize）。
> ② 截图里最刺眼的三处**不是审美问题，是缺陷**：PasswordBox 没有样式（白底黑字）、
> ComboBox 背景不受 token 控制（白底 + 浅字，深色下不可读）、自定义 ScrollBar 模板缺 Track 绑定
> （滑块≈整条、拖不动，只能滚轮）。
> ③ 另有三处隐性缺陷：材质半透明是**一次性本地赋值**（主题切换后根背景不再跟随 → 留旧主题色）、
> 侧栏 Border 不透明（Mica 只在右侧内容区露一半）、页面顶部留白不足把第一个标签裁掉。
> ④ 微软官方《Guidelines for app settings》给的答案很具体：**SettingsCard（标题/描述在左、控件在右）
> + 单列限宽 1000–1100px + BodyStrong 分组标题 + 开关用 ToggleSwitch**。我们目前一条都没用。
> → 整改的核心**不是换颜色，是引入「行 / 卡片」基元并统一度量**。
> ⑤ 范围：设置窗口 / 欢迎窗口 / 仪表盘外壳。**托盘层、插件内部样式、保存语义都不动。**

状态：**M1–M6 已实施并真机验证（2026-12-10）**。审查阶段的 A1（滚动条）在动手前被实测证伪并改写；
实施中又得到五条实锤知识（§六），冒烟又抓到两个只有真机才炸的问题（§七）。
截图存档：`.pi/generated-shots/`（浅色）与 `.pi/generated-shots/dark/`（深色），不进 git。

---

## 一、缺陷清单

### A. 功能性缺陷（先修，它们让界面「看起来像坏了」）

| 编号 | 现象 | 证据 | 根因 | 修法 |
|---|---|---|---|---|
| A1 | ~~右侧滚动条的滑块几乎占满整条、拖不动~~ **已证伪（不是缺陷）** | 实测：现有模板下 `Track.Max=280 / Viewport=120 / ThumbH=32`（比例正确），`Track.Value=100 → ScrollBar.Value=100`（拖动回传正常） | WPF 的 `ScrollBar` 在 `OnApplyTemplate` 里**用代码给 `PART_Track` 接线**，主题模板本来就不写 `TemplateBinding`。实测：**加了 `Value="{TemplateBinding Value}"` 反而让拖动失效**（`ScrollBar.Value` 恒为 0） | **不要动**（只补 `Thumb` 悬停态） |
| A2 | 密钥输入框**白底黑字**（深色主题下刺眼） | 截图「MiniMax 订阅 Key」「MiMo Token Plan Key」 | `Controls.xaml` 只定义了 `TextBox` 样式，**没有 `PasswordBox`**；`PluginPage.xaml.cs` 用的是 `PasswordBox` → 走系统默认模板 | 加 `PasswordBox` 样式（与 TextBox 同源：圆角、token 底色、焦点环） |
| A3 | 下拉框**白底 + 浅灰字**（深色下近乎不可读），展开后的列表同样 | 截图「MiniMax 账号区域」「MiMo 账号区域」 | `Controls.xaml` 对 ComboBox「保留系统模板，只调色」——但 Aero2 的 ComboBox 模板**不吃 `Background`**，弹出层与 `ComboBoxItem` 背景也不受控 | 换成自绘模板：`ToggleButton`（圆角 + 箭头 Path）+ `Popup` + `ListBox` 面板；`ComboBoxItem` 悬停 / 选中态走 token |
| A4 | 主题切换后窗口底色可能**停在旧主题**、材质只剩一半 | `Themes/WindowBackdrop.cs` `MakeSurfaceTranslucent` | 它把根 `Grid.Background` 换成**本地 `SolidColorBrush`** → `DynamicResource` 链路断了，主题切换不再刷新；左侧栏 `Border` 用不透明 `SurfaceBaseBrush` → Mica 透不出来 | 窗口表面改成**资源**（如 `WindowSurfaceBrush`：材质可用时半透明、否则实心），由 `ThemeService` 写入；根容器与侧栏都引用它 |
| A5 | 页面第一个标签被裁掉 | 截图顶部「刷新间隔（分钟）」只剩下半截 | 页面 `ScrollViewer` 内 `StackPanel Margin="0,4,8,0"` + 窗口内容区 `Margin="24,20,24,0"` → 顶部留白被滚动裁切区吃掉 | 页头与内容区统一留白（见 C2 的页头基元） |
| A6 | 导航树选中态是**系统蓝实心矩形**、无圆角 / 无悬停 / Win32 展开箭头 | 截图左侧 | `TreeView` / `TreeViewItem` 「保留系统模板，只调色」；选中背景来自系统主题 | 自绘导航项模板（36 高、圆角 4、悬停 subtle、选中 subtle + 左侧 3px 强调色竖条），分组标题单独样式 |

### B. 设计系统只落地了一半

| 编号 | 问题 | 证据 |
|---|---|---|
| B1 | 度量 token 基本闲置：页面全是字面量 | 标签列宽有 `140 / 100 / 56 / 44 / 76` 四种；按钮固定宽 `88 / 92 / 80 / 72 / 104 / 112 / 120 / 58 / 46 / 56`；`Margin="0,14,0,12"`、`Margin="0,12,0,0"` 之类遍布；`Metrics.xaml` 的 `Space*Margin` 几乎没人用 |
| B2 | code-behind 里还有硬编码颜色（违反 AGENTS「颜色一律走 token」） | `PluginPage.xaml.cs`：`Brushes.Gray` ×4、`Color.FromArgb(40,120,200,255)`；`PluginsPage.xaml.cs`：`Brushes.Gray` ×2、`Brushes.DimGray` ×2、`Color.FromArgb(30,0,0,0)` |
| B3 | code-behind 里字阶与窗口/插件页不一致 | `FontSize = 12 / 13 / 14 / 16 / 22` 混用；插件字段 label 没写字号 → 落到 WPF 默认 12，比控件（14）还小；密钥 label 是 SemiBold 12 → 像标题，层级倒挂 |
| B4 | 缺的 token：阴影、导航度量、窗口表面、焦点环、列表选中态、输入框悬停态 | `dashboard.css` 里 `box-shadow: 0 6px 24px rgba(0,0,0,.5)` 是字面量；`ThemeTokens` 没有 shadow / nav 项度量 / focus 颜色 |
| B5 | 没有「行 / 卡片」基元 | 11 个页面各自写 Grid 拼 label + 控件；层级靠间距硬凑 |

### C. 信息架构与排版（对照官方指南）

| 编号 | 问题 | 官方/参考做法 |
|---|---|---|
| C1 | 没有 SettingsCard 行：label、说明、控件三者关系每页不同 | 官方 SettingsCard：`Header` + 可选 `Description` + 右侧 action control，整卡可点 |
| C2 | 内容区**不限宽** → 输入框拉满整行（截图里 1300px 宽的输入框） | 官方：可滚动单列，**最大宽度约 1000–1100px** |
| C3 | 控件宽度策略混乱：TextBox 拉满、ComboBox `220 / 260 / 160`、按钮固定宽 → 同一页三种对齐 | 统一：输入类限宽（文本 320、选择 220、按钮按内容 + `Padding`），去掉所有固定 `Width` |
| C4 | 二元设置用 CheckBox | 官方：开/关用 **ToggleSwitch**；≤5 个互斥选项用 RadioButton |
| C5 | 「即时生效」与「点保存才生效」混用（主题、光标边界、自动接管是即时改，其余走保存按钮） | 官方建议「改了立刻生效，不要确认按钮」。**这是行为改动，不在本次范围**（会牵动 docs/design/31/32 的草稿与 `SettingsMutator`），先只记录 |
| C6 | 导航缺图标、缺分组标题样式、「关于」不在底部固定位；插件子项用 emoji 文本 | WinUI NavigationView：项高 36、圆角 4、图标 20px、设置项固定在最底 |
| C7 | 校验 / 确认弹窗是 Win32 `MessageBox`（`Settings/Dialogs.cs`），与窗口风格不一致 | 可选：换成主题化对话框（工作量中等，无测试网） |
| C8 | 窗口图标是旧式 `.ico`，与 Fluent 标题栏不搭 | 低优先，重绘或沿用 |

### D. 副屏仪表盘（Web）

| 编号 | 问题 |
|---|---|
| D1 | 阴影是字面量（缺 `--shadow-*` token）；卡片无悬停 / 焦点态、无过渡 |
| D2 | 编辑态虚线框与选中态对比弱；缩放手柄用强调色实心块，观感偏重 |
| D3 | 布局工具条按钮是自绘一套，与 WPF 侧按钮不同源（圆角 / 内边距 / 字号三处都不一样） |
| D4 | 缺 `:focus-visible` 与 `prefers-reduced-motion` |
| D5 | 插件内部样式各家自写（token 只给变量）→ 卡片之间字号 / 间距不齐。**只规范卡片外壳与标题**，不强制插件内部 |

---

## 二、整改方案（每一步都可单独中止）

| 阶段 | 内容 | 产出 | 风险 | 验证 |
|---|---|---|---|---|
| **M1 修缺陷**（A1–A6） | `Controls.xaml` 补 `PasswordBox` / 重写 `ComboBox`（含 Popup 与 Item）/ 重写 `ScrollBar`（补 Track 绑定）/ 导航项模板；页面顶部留白修正 | 截图里三处「坏掉」的地方恢复正常 | **中**：自绘模板的交互细节（展开、键盘、拖动）无自动化测试兜底 | `tools/smoke/*.ps1` 三个脚本 + 人工逐页点开；深浅两套各跑一遍 |
| **M2 token 补齐 + 页面栅格化**（B1–B5） | Core 加 token（阴影 / 导航度量 / 窗口表面 / 焦点环 / 悬停与选中态）→ 同步 `tokens.css` + `Tokens.*.xaml` + `Metrics.xaml`；新增 `SettingsCardRow` / `SectionHeader` / `PageHeader` 样式；11 个页面改用样式与 token，去掉字面量；code-behind 去 `Brushes.Gray` 与字面量字号 | 页面第一次「长」得像同一套系统 | 中：改 11 个页面 + 2 个 code-behind，App 层无测试 | `tools/check.ps1`（产物一致性单测会兜住 token 漂移）+ smoke + 人工 |
| **M3 结构与层级**（C1–C4、C6） | 页头（标题 + 描述）；分组卡片；内容列限宽 1000；控件宽度策略统一；CheckBox → ToggleSwitch（二元项）；导航图标（Segoe Fluent Icons 字体）与「关于」固定底部 | 层级与阅读节奏正常 | 中：ToggleSwitch 是新模板；导航图标要确认字体在 Win10 可用（回退 Segoe MDL2 Assets） | 同上 + 人工看图 |
| **M4 材质修正**（A4） | 窗口表面资源化（`ThemeService` 决定半透明 / 实心），侧栏与内容区共用；主题切换后仍正确 | Mica 真的可见且不残留旧色 | 低 | 深浅切换人工验证 |
| **M5 仪表盘外壳**（D1–D5） | 阴影 token、卡片态与过渡、工具条按钮与 WPF 侧同源参数、`:focus-visible` / `reduced-motion` | 副屏与设置窗口观感统一 | 低（纯 CSS） | `node --test` + 副屏目检 |
| **可选 M6**（C7、C8） | 主题化对话框替换 `MessageBox`；窗口图标重绘 | — | 中 / 低 | smoke |

**建议顺序与中止点**：M1 单独可交付（修的是缺陷，不是审美）→ 满意再进 M2 → M3 是收益最大的一步（真正变成 Win11 设置页的样子）→ M4/M5 收尾。M6 单独评估。

## 三、验证

- 单一入口：`powershell -NoProfile -ExecutionPolicy Bypass -File tools\check.ps1`
  （token 增删由 `ThemeArtifactTests` 断言「产物 == 源头」，包括反向检查「产物里不能有源头之外的 token」）。
- 界面冒烟（需本机桌面、不入 CI）：`tools\smoke\settings-pages.ps1` / `settings-actions.ps1` / `plugin-examples.ps1`
  —— **深浅两套各跑一遍**（M1 起必须）。
- 人工清单：① 每个下拉框展开后的可读性；② 每个页面滚到底、拖滚动条；③ 主题切换后窗口底色；
  ④ 键盘 Tab 走一圈有焦点环；⑤ 副屏卡片在浅色壁纸上的可读性。
- 截图存档放 `.pi/generated-*`（不入 git）。

## 四、明确不做

- 不动托盘层（图标 / tooltip / 右手菜单）——docs/design/29 与 archive/25 的结论。
- 不强制第三方插件样式；只改内置 7 个插件里已经 token 化的部分与卡片外壳。
- **不改「保存 / 取消」的保存语义**（C5 只记录）：牵动 docs/design/31 草稿模型与 32 的 `SettingsMutator`。
- 不引 WPF-UI / WinUI 3 / Fluent Web Components（docs/design/38 §二、§十一 已定案）。
- 不动副屏容器窗口（全屏无边框，材质无承载面）。

## 五、相关文档

- `docs/design/38` —— 上一轮 Fluent 落地的实施记录与实锤知识（`FontWeight` 资源类型、`SPI_GETACCENTCOLOR` 不存在、画刷冻结）
- `docs/design/31` / `32` —— 设置草稿与唯一写入口（本次不改其语义）
- `docs/design/23` —— 布局编辑器（工具条与参考线的配色归属）
- 官方参考：[Guidelines for app settings](https://learn.microsoft.com/en-us/windows/apps/design/app-settings/guidelines-for-app-settings)、
  [Fluent 2 Layout](https://fluent2.microsoft.design/layout/)（4px 基准间距档：2/4/6/8/10/12/16/20/24/28/32/36/40/48/52/56）

---

## 六、实施记录（2026-12）

### 落地了什么

| 阶段 | 内容 | 位置 |
|---|---|---|
| token | 新增颜色 `SurfaceWindow / SubtleHover / SubtleSelected`；数值 `ControlHeight 32 / NavItemHeight 36 / NavPaneWidth 248 / ContentMaxWidth 1000 / IconSize 16 / InputWidth 260 / InputWidthNarrow 160`；文本 `FontFamilyIcon` + 四档阴影 `Shadow4/8/16/28` | `Core/Themes/ThemeTokens.cs` → `tokens.css` / `Tokens.*.xaml` / `Metrics.xaml`（产物一致性单测把关） |
| M1 | `PasswordBox` 样式；`ComboBox` + `ComboBoxItem` 自绘模板；导航项 / 导航分组模板（36 高、圆角、悬停、选中竖条）；`Thumb` 悬停 / 拖动态；焦点环 | `App/Themes/Controls.xaml` |
| M2 | 全局 `TextBlock` 基线 14；`SectionHeaderStyle / SettingTitleStyle / SettingDescriptionStyle / HintTextStyle / SettingCardStyle / SettingRowStyle`；`SettingRow` 基元；11 个页面去字面量（Margin / Width / FontSize / `Brushes.Gray`） | `App/Settings/*`、`App/Settings/SettingRow.cs` |
| M3 | 页头（标题 + 一句话说明，`ISettingsPage.Description`）；内容列限宽 1000；控件宽度三档（输入 260 / 短输入 160 / 按钮按内容）；二元设置 → `ToggleSwitchStyle`；导航图标（Segoe Fluent Icons，码位已渲染验证）；危险按钮样式 | `SettingsWindow.xaml(.cs)`、各页 |
| M4 | 窗口表面改成**资源** `SurfaceWindowBrush`（材质可用时半透明、否则实心）；侧栏与内容区共用；材质调用失败时按窗口回退实心 | `Themes/ThemeService.cs`、`Themes/WindowBackdrop.cs` |
| M5 | 卡片阴影 / 悬停态走 token；布局工具条按钮与 WPF 侧同高（`--control-height`）；`:focus-visible`；`prefers-reduced-motion` | `src/frontend/css/dashboard.css` |
| M6 | 主题化对话框替换 Win32 `MessageBox`（图标字形 + token 化按钮；「否」是默认与取消按钮，回车 / Esc 都不会误确认） | `App/Settings/ContentDialog.xaml(.cs)`、`Dialogs.cs` |

### 四条实锤知识（设计与实现不一致 / 审查时被推翻的地方）

1. **`ScrollBar` 模板不要给 `PART_Track` 加 `Maximum / Value / ViewportSize` 的 `TemplateBinding`。**
   审查时我判它「缺绑定 → 滑块整条、拖不动」，实测**证伪**：WPF 的 `ScrollBar` 在 `OnApplyTemplate`
   里用代码给 `PART_Track` 接线，主题模板本来就不写绑定。
   实测数据：`Track.Max=280 / Viewport=120 / Thumb=32`（比例正确）；`Track.Value=100 → ScrollBar.Value=100`；
   而**加了 `Value="{TemplateBinding Value}"` 后 `ScrollBar.Value` 恒为 0**（拖动失效）。
   → 结论：现状是对的，别改（只补了 `Thumb` 的悬停 / 拖动态）。
2. **Aero2 的 `ComboBox` 模板不吃 `Background`**，所以「保留系统模板、只调色」在深色主题下就是白底浅字
   → 必须自绘模板（`ToggleButton` + `Popup` + `ItemsPresenter`）。本项目没有可编辑下拉，模板只支持 `IsEditable=False`。
3. **窗口表面不能一次性本地赋值**（原 `MakeSurfaceTranslucent` 改根容器 `Background`）——
   断了 `DynamicResource` 链路，主题切换后窗口底色停在旧主题。正确做法：把「半透明 / 实心」做成
   **资源**（`SurfaceWindowBrush`）由 `ThemeService` 注入，窗口根容器引用它；
   某个窗口材质调用失败时用**窗口级资源**覆盖成实心。
4. **隐式 `TextBlock` 样式不要设 `LineHeight`**：它管不到单独放大字号的文本块（徽标 22px、标题 20px），
   强行 20px 行高会把大字裁掉。需要精确行高的样式（分组标题 / 说明）自己成对设 `FontSize` + `LineHeight`。
5. **内容列限宽要用「`*` + `MaxWidth` 的两列」**：`MaxWidth` + `HorizontalAlignment=Left` 会塌成内容宽度
   （`ScrollViewer` 的期望宽度是 0 → 页面直接消失）；`Stretch` + `MaxWidth` 会被居中。
   `ColumnDefinition` 有 `MaxWidth` → 左列 `Width="*" MaxWidth="1000"` + 右列 `*` 留白。

### 导航图标码位（渲染验证过，Win11 Fluent Icons / Win10 MDL2 都有）

常规 `E80F` · 外观 `E790` · 副屏 `E7F4` · 显示与布局 `E8A9` · 壁纸 `E8B9` · 插件 `E71D` ·
场景 `E8F1` · 定时 `E917` · 关于 `E946`；对话框：信息 `E946` · 警告 `E7BA` · 错误 `E814` · 询问 `E897`。

### 验证

- `tools/check.ps1`：**全部通过**（编译 / .NET 单测 / 格式 / 前端单测 / JS 语法 / 架构预算 / 链接）。
  产物一致性单测已扩展：`ResourceTypes()` 现在扫 `Themes/*.xaml` 全部字典（新增字典不必改测试）；
  对比度断言新增 `SurfaceWindow / SubtleHover / SubtleSelected` 三个表面。
- 界面冒烟（`tools/smoke/*.ps1`）与真机目检：**待跑**。注意点：
  导航项 `Header` 必须是字符串（冒烟靠 UIA 的 TreeItem 可访问名）；对话框按钮可访问名保持「确定 / 是 / 否」。


---

## 七、真机验证与冒烟抓到的两个问题（2026-12-10）

### 冒烟抓到的（编译 / 单测 / 产物一致性单测都抓不到）

| 问题 | 现象 | 根因 | 修法 |
|---|---|---|---|
| **设置窗口直接打不开** | 冒烟报「找不到被测程序的窗口」，日志里是 `XamlParseException: Unable to cast object of type 'System.Double' to type 'System.Windows.GridLength'` | `ColumnDefinition.Width` 是 **GridLength**，我给了 Double token（`NavPaneWidthValue`）。现有的类型表单测只比「属性名 ↔ 资源元素类型」，管不到「同一个属性名在不同元素上类型不同」 | 导航栏改成 `ColumnDefinition Width="Auto"` + `Border Width="{DynamicResource NavPaneWidthValue}"`；**新增单测 `GridDefinitionsOnlyTakeGridLengthResources`**（故意写错会红，已验证不是空测试） |
| **插件总览在导航里是一行空白** | 截图里「插件」和「月历」之间有一条看不见也点不到的空行 | `AddNavItem("plugins", null, …)` → `Header = string.Empty`（历史遗留） | 给它 `Header = "插件总览"` |

### 目检结果（浅色 + 深色各跑一遍 `tools/smoke/settings-shots.ps1`）

| 项 | 结果 |
|---|---|
| 密钥输入框（原截图的白底） | ✅ 深浅两套都是 token 底色 + 圆角 + 焦点环 |
| 下拉框（原截图的白底浅字） | ✅ 自绘模板；选中文本过长时省略号收尾 |
| 导航 | ✅ 图标字形正常（无豆腐块）、圆角选中底 + 左侧强调色竖条、分组可折叠 |
| 卡片 / 行 / 页头 | ✅ 标题 + 一句话说明；设置行左文右控；内容列左对齐限宽 1000 |
| 二元设置 | ✅ 开关（ToggleSwitch），不再是复选框 |
| 空列表态 | ✅ 场景 / 定时为空时显示提示，卡片不再撑满整页 |
| 日志 | ✅ 新增行里没有 ERROR / 异常 |
| 主题化对话框 | ✅ 真机点开看过（图标 / 标题 / 正文 / 强调色「确定」）；标题栏固定写 ScreenMate，避免与内容区标题重复 |

### 冒烟脚本的三处改动

1. **新增 `tools/smoke/settings-shots.ps1`**：逐页截图（含每个插件页 + 滚到底的第二张 + 一个校验弹窗），
   产物在 `.pi/generated-shots/`。两个坑写进脚本注释：
   ① 接管模式下设置窗口会被摆在副屏、被全屏容器盖住 → 截图全黑，所以先 `SetWindowPos` 挪回主屏左上角再截；
   ② 选中「插件」命中的是**分组**（Tag 为空）→ 页面不会切，要选「插件总览」。
   ③ 主体包在 `try / finally` 里：中途抛错也会收尾（否则实例留在跑 → 光标被关在主屏、显示布局停在临时位置）。
2. **`Close-ModalDialog` 改成两轮**：先扫完所有候选窗口找「按钮名对得上」的，再考虑「单按钮兜底」，
   且兜底只对**模态**窗口生效。
   原因：副屏容器里的 WebView2（仪表盘）也是进程的顶层窗口、也没有导航树，
   而且可能刚好只有一个可见按钮（待办的「＋ 添加」）→ 旧的单按钮兜底会把那个按钮当「确定」点掉（实测踩到）。
3. 兜底调用都包了 `try/catch`（元素过期 / 不支持 InvokePattern 不该让整个脚本抛错）。

### 一次事故与还原（留档）

跑冒烟时脚本中途抛错 → 实例留在跑 → 我按精确 PID 强杀 → **副屏停在「无接缝布局」的临时位置**、
光标裁剪也还在。处理：`ScreenMate.App.exe --seam-restore`（按字节级还原记录应用，rc=0）+
`tools/emergency/release-cursor.ps1` 确认「光标未被裁剪 / 越界探测通过」。
→ 教训写进脚本：`try / finally` 收尾；强杀进程后必须补一次 `--seam-restore`。