# 48 官方皮肤「舷窗」（全息浮空座舱）

> 状态：现行（2026-12-27）
>
> 结论：给四个内置插件做一套**只在官方内容预设「舷窗」里启用**的全息浮空皮肤（skin id = `cockpit`）。
> 壁纸 = 窗外风景；四个插件**不画卡片底线 / 底框**，内容以全息投影的方式浮在风景上，中间留空；
> 原有标准皮肤与所有插件功能 / 设置保持不变。
> 预设与布局在 `Core/Settings/OfficialScenes.cs`（纯逻辑），皮肤契约由 `AppSettings.DashboardSkin` →
> `theme.json.skin` → 宿主页 `html[data-skin]` → 插件 `ctx.appearance.skin` 一条链传递。

## 一、设计意图（SAO 式全息浮空 · 圆润流畅）

- **整屏即座舱（中间不放任何 HUD 图形）**：壁纸就是舷窗外的风景；`#hud-layer` 只保留
  **中心一点极淡冷光 + 四周极淡暗角**，中间区域完全留空。**不做**准星 / 菱形 / 刻度 / 俯仰梯 /
  航向带 / 速度带 / 角标 / 扫描线 / 霓虹堆料——简约到底，风景本身就是主角。
- **真·全透明浮空**：`.plugin` 不画底色、不描边、不画圆角矩形、不铺整块暗雾/蒙版，
  内容直接浮在窗外风景上（SAO 式全息投影）。
- **按壁纸明暗自动换墨水（亮底可读性）**：`dashboard.js` 的 `applyCardLook` 在 cockpit 皮肤下
  强制用「无卡片底（opacity 0）」的中性适配判断墨水极性：暗壁纸 → 浅色字 + 深色三层紧轮廓晕；
  亮壁纸 → 深色字 + 浅色三层轮廓晕（同样经 `--glass-text-shadow` 中继进插件 iframe，
  宿主标题也用它）；语义色 / 数据色随极性自动调明暗保读。文字阴影用 CSS 变量与颜色 token
  （`--surface-base` / `--text-on-brand`），不在 JS 里写颜色字面量。
- **圆润 / 流畅**：
  - 面板标题 = 发光圆点 + 字距标题 + 一条向右淡出的渐隐基准线；面板编号是**语义面板 ID**
    （时间 01 / Token 02 / 系统监控 03 / 天气 04，与预设布局一致；拖动卡片后不表示空间位置）。
  - 仪表全部改成圆头弧线（`stroke-linecap: round`）、柔和光环、圆点色标；进度条用圆头光条 / 胶囊轨道；
    7 天温标条恢复胶囊圆角；不再用硬分隔线 / 硬边框 / 刻度尺底纹。
- **单一冷色强调**：结构线、曲线统一用现有 token `--info`（Blue Tint30）；
  数据色（`--data-*`）与厂商品牌色只表达指标身份 / 状态，不铺底。
- **数字是主角**：读数与技术标签用系统自带 Bahnschrift（DIN 风格工程字体，中文回退到 Segoe / 雅黑）
  + `tabular-nums`；不引第三方字体。
- **信息不缩水**：时间插件的日期 / 农历 / 节日 / 年度进度、天气的全部层级、系统监控的遥测车道与
  次要读数、Token 用量的配额账本都保留（高度不够时仍由插件自己的自适应降档负责；
  驾驶舱皮肤里系统监控的趋势小图不单独占位，标准皮肤照旧显示）。
- **亮 / 暗壁纸都读得清**：预设外观快照 = 不透明度 **64%** / 模糊 **16px** / 显示外框线 / **关闭智能底色**
  （全透明面板本身不画底，这组值在 cockpit 皮肤下由 `dashboard.js` 强制按 opacity 0 判墨水极性，
  其余场景仍按原玻璃层对比度阈值生效）。

## 二、官方预设「舷窗」

- 入口：设置 → 显示 → 内容预设（排在最前，带「官方」标记）；命令行 `--scene 舷窗` 或 `--scene official-cockpit`。
- 不可改名 / 删除 / 更新为当前；应用时与用户预设走同一条写时复制保存路径。
- 预设快照（`OfficialScenes.CreateCockpit`）：
  - 插件：`clock, weather, sysmon, token-usage`（内置 4 个；第三方插件按场景白名单隐藏）；
  - 皮肤：`cockpit`；外观：64% / 16px / 外框开 / 智能底色关；
  - 布局：按目标副屏 **CSS 视口**（物理像素 ÷ DPI/96，无副屏回退 1920×1080）生成归一化自由布局；
  - **壁纸：保留当前设置**（`PreserveWallpaper = true`；首装默认壁纸本来就是必应每日一图）。
- 布局几何（`OfficialScenes.BuildCockpitLayout`）：
  - 右侧：天气**全高**一列；左侧自上而下：时间 / Token 用量 / 系统监控，三张卡同宽对齐；
  - 两侧列宽 = `clamp(round(innerW × ratio), 列最小, 600)`（标准 25% / 紧凑 27%）；
  - 中间从顶到底完全留空：**连续留白 ≥ 屏宽 35%**（1920×1080 实测 944px ≈ 49%）；
  - 标准 / 紧凑分界 `cssH >= 1040`；竖屏（宽 < 高 × 1.15）/ 过小（< 1024×600 或排不下最小尺寸）回退固定网格；
  - 全部先按整数像素算矩形再归一化，任何越界 / 重叠 / 低于插件 `minSize` 都回退网格。
- 退出：应用其它预设（`Skin` 回到 `standard`）、「恢复默认仪表盘」（`DefaultDashboard.Apply` 重置为标准皮肤）
  或修改外观；皮肤不会残留。

## 三、场景快照扩展（`Core/Settings/Scene.cs`）

场景现在也快照**皮肤、卡片外观、布局**（`Skin` / `CardOpacityPercent` / `CardBlurPx` /
`CardBorder` / `CardSmartColor` / `LayoutMode` / `Layout` / `PreserveWallpaper`）：

- `CreateFrom` / `UpdateFrom` 快照当前设置（布局深拷贝）；
- `ApplyTo` 写回全部字段；`PreserveWallpaper = true` 时跳过壁纸字段；
- **旧预设兼容**：旧 JSON 缺字段 → 皮肤=标准、外观=默认（切回旧预设不会残留驾驶舱外观）、
  `LayoutMode = ""` → **保持当前布局不变**（旧场景本来就不掌控布局）。
- 应用预设会经 `SettingsContext.ReloadAllPages` 重新读入所有已打开设置页（避免旧页面里的布局草稿覆盖回去）。

## 四、皮肤契约

| 层 | 机制 |
|---|---|
| 宿主设置 | `AppSettings.DashboardSkin`（默认 `standard`，归一化在 `DashboardSkins`） |
| 宿主 → 页面 | `theme.json` / `theme` 事件带 `skin`；`dashboard.js` 写 `html[data-skin]` |
| 宿主页样式 | `dashboard.css` 里 `html[data-skin="cockpit"]`（浮空面板 / 渐隐标题线 / 座舱氛围层） |
| 宿主 → 插件 | `ctx.appearance.skin`（`plugin-host.js` 的 BASE_APPEARANCE + `dashboard.js` 的 pushAppearance） |
| 插件 iframe | SDK 收到 `sm.state` / `sm.appearance` 时把皮肤写到 `html[data-skin]`；插件 CSS 用 `html[data-skin="cockpit"]` 作用域化 |
| 高对比度 | 皮肤样式整块包在 `@media (forced-colors: none)` 里；系统高对比度下让位给原有 Canvas / Highlight 规则 |

**不改**：插件 manifest、插件设置、数据桥、桥权限、插件功能逻辑。未知皮肤 id 一律归一化为 `standard`。

## 五、四个插件的皮肤要点（`plugins/*/style.css` 与 `index.js` 的驾驶舱分支）

- **时间 clock**：全息大号时间（Bahnschrift，冷色冒号 / 秒 + 轻辉光），日号进入**秒进度环**
  （圆头进度弧 `stroke-dashoffset` 500ms 线性补间 + 细虚线刻度圈）；月 / 年 / 星期 / 农历 / 节日 /
  年度进度全部保留（年度进度 = 圆头光条）；去掉机身底板与阴影。
- **系统监控 sysmon**：驾驶舱分支输出 2×2 的 **270° 圆头弧形表盘**（CPU / 内存 / 每块 GPU 一只）：
  淡刻度环 / 极淡内外细环 + 数据色圆头弧 + 发光指针 + 中央大号读数（Bahnschrift）+ 「占用」小标 + 次要读数列；
  指针与弧线按上一拍数值做 500ms 缓动；矮态切 4 列小表盘（收起次要读数 / 小标）；
  标准皮肤的原「车道」结构完全保留。
- **Token 用量 token-usage**：驾驶舱分支给每个额度窗口输出**燃料表盘**（圆头弧 + 发光指针 + 中央「剩余 %」，
  淡刻度圈 / 极淡外环、无内环），下方保留窗口名 / 警示 / 胶囊配速条 / 时间进度 / 重置时间；**正常额度用中性冷色（`--info`），
  将尽 / 告急才切 `--warning` / `--danger`**，品牌色只留在厂商圆点色标（避免「99% 剩余却是红色告警」）；
  窄卡（`@container max-width: 26em`）表盘缩一档；余额类厂商用技术字体大号金额 + 渐隐底线。
- **天气 weather**：天气图标套柔光环（Hero 区不铺矩形渐变底，保持全透明）；24h 曲线 3×4 示波器网格
  （更淡）+ 冷色辉光；7 天改成带圆点编号（01–07）的飞行条（无行间硬线，靠留白分隔，温标条 = 胶囊圆角条）；
  温度大号读数用 Bahnschrift；层级 / 降档 / 多地点不变；文字阴影统一走 `var(--glass-text-shadow)`。

## 六、动效（克制且可关）

整套皮肤只有这些动效，全部在 `prefers-reduced-motion: reduce` 下关闭：
- 皮肤切入 500ms 上浮淡入（卡片 opacity + translateY）；
- 表盘指针 / 弧线 500ms 缓动补间（每次刷新用上一拍数值做 CSS 变量起止点，动画的是标准属性
  `transform` / `stroke-dashoffset`；自定义属性只作起止值，不是动画目标）；
- 时间秒环 500ms 线性补间。

## 七、视觉回归与验证

- 单测：`OfficialScenesTests`（横屏多分辨率不重叠 / 边界 / 最小尺寸 / 中间留白 ≥35% / 竖屏回退 / 快照字段）、
  `SceneTests`（皮肤外观布局快照、保留壁纸、旧预设兼容）、`DefaultDashboardTests`（恢复默认清皮肤）、
  `plugin-frame-sdk.test.mjs`（皮肤属性落到 iframe 根元素与切回标准）。
- 截图：`LayoutShotProbe` 支持 `--preset <id或名字>`（预设布局 / 外观 / 皮肤一起用）与 `--skin`：
  `ScreenMate.App.exe --layout-shot out.png --preset official-cockpit --css 1920x1080 --wallpaper <图> --wait 9000`。
  目检分辨率：1366×768 / 1600×900 / 1920×1080 / 2560×1440，亮 / 暗 / 高细节壁纸，标准皮肤对照。
- 门禁：`tools/check.ps1`（设计门禁 / 插件规范门禁 / 前端单测全覆盖）；
  `tools/check-design.py` 的 `RUNTIME_CSS_VARS` 登记了运行时变量
  （`sm-o-from/to`、`sm-a-from/to`、`tu-o-from/to`、`tu-a-from/to`、`tu-dial-accent`）。

## 八、非目标

- 不做用户自选皮肤商店 / 第三方皮肤包（皮肤 id 只服务官方预设）；
- 不改插件功能设置、不做「每预设独立的插件设置值」；
- 不加新设计 token（复用 `--info` 与现有字阶 / 间距 / 描边 / 圆角 token；字体在皮肤样式里本地声明）；
- 不做扫描线 / 故障闪烁 / 霓虹泛光 / 硬边框硬角标；
- 不替换用户壁纸（窗外风景由用户当前壁纸决定）。
