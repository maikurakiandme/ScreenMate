# 默认仪表盘（默认布局 / 默认外观 / 恢复默认）

> 状态：现行（2026-12-19）
>
> 结论：全新安装的副屏默认是一套**按 4 个内置插件设计的自由布局**（2026-12-24：月历并入「时间」后从 5 张变 4 张），并配套启用「智能卡片底色」等外观能力；
> 设置 → 显示页提供「恢复默认仪表盘」整体重置。布局由 `ScreenMate.Core.Settings.DefaultDashboard`
> 按目标副屏的 **CSS 视口（物理像素 ÷ 缩放）** 计算成比例坐标，App 层只负责接线。

## 一、要解决的问题

1. 原先全新安装是「4 列固定网格 + 默认 90% 不透明 / 无智能底色 / 无壁纸」：5 张卡片按网格硬排，
   时钟、天气、月历、系统监控挤在同样大小的格子里，既不好看也没有语义层次。
   （2026-12-24 起月历并入「时间」插件，内置插件为 4 个：`clock` / `weather` / `sysmon` / `token-usage`。）
2. 卡片外观能力（不透明度 / 模糊 / 外框线 / 智能卡片底色）默认只用到一半，看不出设计意图。
3. 用户把布局改乱后没有「整体回到默认」的入口（只有「重置为网格」与「恢复默认外观」两个局部按钮）。

## 二、默认值（唯一来源：`Core/Settings/DefaultDashboard.cs`）

### 2.1 卡片外观

| 项 | 默认值 | 说明 |
|---|---|---|
| 不透明度 `DashboardCardOpacity` | **76%** | 留出壁纸的通透感，同时保证无壁纸 / 亮壁纸下文字清晰 |
| 模糊 `DashboardCardBlur` | **30px** | 与官方 `GlassBlur` token 一致；`CardAppearance.DefaultBlurPx` 不变 |
| 外框线 `DashboardCardBorder` | **显示（true）** | 无壁纸或亮壁纸时给卡片一圈发丝线，避免「糊成一片」 |
| 智能卡片底色 `DashboardCardSmartColor` | **开（true）** | 跟随壁纸取色（docs/design/45），文字极性自动适配 |

`CardAppearance.Defaults` 同步改为这组值（「恢复默认外观」与「恢复默认仪表盘」指向同一份）。
已有设置文件里写过的外观字段保持原值，不会被迁移；只有缺字段的极老配置（< v1.25）会落到新默认。
`DashboardCardBlur` 显式写 30，保持与 `DashboardBlur` 旧字段兼容映射的语义一致。

### 2.2 插件顺序与启用

- 默认 `PluginOrder`：`clock, weather, sysmon, token-usage`（内置 4 个；`clock` 显示名「时间」）；
- 内置 4 个 id 从 `DisabledPlugins` 中移除（确保启用）；
- **其他（第三方）插件的启用状态与 id 保留不动**；`PluginOrderResolver` 会把未列出的插件按 id 排在后面。

### 2.3 默认壁纸（仅全新安装）

全新安装（`settings.json` 不存在）时把 `WallpaperNetworkSource` 设为 `BingDaily`（必应每日一图，国内直连、零配置、
失败保留深色底，见 docs/design/44）。**「恢复默认仪表盘」不动壁纸**（用户主动清空壁纸不能被偷偷改回必应）。

## 三、默认布局几何（`DefaultDashboard.BuildLayout(cssW, cssH)`）

输入是目标副屏的 **CSS 像素视口**（宽、高）：

- 来源：副屏 `DisplayInfo.Rect`（物理像素）÷ (`Dpi / 96`)，与 WebView2 的 CSS 视口一致；
- 无副屏 / 无选中时用回退 **1920×1080**；竖屏（宽 < 高 × 1.15）回退为**固定网格**（`LayoutMode = grid`，`Layout = []`）；
- 输出 `List<LayoutItem>`，坐标按 `x / cssW`、`y / cssH` 归一化（0..1），全部在边界内、互不重叠；
- 所有边距 / 间距是**整数 CSS px**，先按像素算矩形再归一化（避免比例取整误差导致 1px 重叠）；
- 布局包含内置 4 个插件；第三方插件由前端既有 `ensureFreeLayoutEntries` 自动补位。

### 3.1 标准（横向、CSS 高 ≥ 1040）——三列四卡

```
┌──────────────┬────────────────┬──────────────────┐
│ token-usage  │                │                  │
├──────────────┤ clock（时间）   │ weather          │
│ sysmon       │ （全高）        │ （全高）          │
│              │                │                  │
└──────────────┴────────────────┴──────────────────┘
```

像素公式（`w = cssW, h = cssH`）：

- `margin = 24`，`gap = 16`；`innerW = w - 48`，`innerH = h - 48`；
- `weatherW = clamp(round(innerW × 0.334), 500, 900)`；`leftW = innerW - weatherW - 16`；
- `colA = round(leftW × 0.468)`（`token-usage` / `sysmon` 列）；`colB = leftW - colA - 16`（`clock` 列）；
- `tokenH = clamp(round(innerH × 0.357), 320, 440)`；`sysmonH = innerH - tokenH - 16`；
- 位置：`token-usage (24, 24, colA, tokenH)`、`sysmon (24, 24+tokenH+16, colA, sysmonH)`、
  `clock (24+colA+16, 24, colB, innerH)`、`weather (w-24-weatherW, 24, weatherW, innerH)`。

关键分辨率结果：
- 1920×1080：token 576×368、sysmon 576×648、clock（时间）639×1032、weather 625×1032；
- 1920×1200：token 411 高 / sysmon 725 高；2560×1440：token 440 高（上限） / sysmon 936 高；
- 2560×1080（带鱼屏）：weather 838 宽、其余按比例变宽；均无滚动条 / 裁切。

### 3.2 紧凑（横向、CSS 高 < 1040）——三列四卡

```
┌──────────┬──────────┬──────────────┐
│          │          │ token-usage  │
│ clock    │ weather  ├──────────────┤
│ （时间）  │ （全高）  │ sysmon       │
│ 全高      │          │              │
└──────────┴──────────┴──────────────┘
```

像素公式：

- `margin = h >= 800 ? 24 : 16`，`gap = h >= 800 ? 16 : 12`；`innerW = w - 2×margin`，`innerH = h - 2×margin`；
- 三列等宽：`colW = floor((innerW - 2×gap) / 3)`（第三列吃掉取整余数）；
- `tokenH = h >= 800 ? 372 : 320`（372 = 双厂商窗口 Token 卡不出滚动条的实测下限，340 仍会出）；
  `sysmonH = innerH - tokenH - gap`；
- 左列 `clock`（时间）全高，中列 `weather` 全高，右列 `token-usage` / `sysmon`。

关键分辨率结果：
- 1600×900：列宽 506，clock 506×852 / weather 506×852 / token 508×372 / sysmon 508×464；
- 1536×864：列宽 485，clock 485×816 / token 372 / sysmon 428；
- 1280×720：margin 16 / gap 12，列宽 408，clock/weather 全高 688，token 320 / sysmon 356。

### 3.3 竖屏 / 无法排布

`cssW < cssH × 1.15` 或宽/高不足以放下卡片最小尺寸时，返回空布局 → `Apply` 把 `LayoutMode` 设为 `grid`、清空 `Layout`
（由网格自动列数接管）。

## 四、应用时机与持久化语义

0. **皮肤**：`Apply` / `ApplyFresh` 把 `DashboardSkin` 重置为标准皮肤（`standard`）——「恢复默认仪表盘」同时退出官方预设「舷窗」的驾驶舱皮肤（docs/design/48）。
1. **全新安装**（`App.xaml.cs` 启动时 `!File.Exists(settings.json)`）：
   - 在拓扑枚举之后、`SettingsMutator` 构造之前，把 `DefaultDashboard.ApplyFresh(_appSettings, cssW, cssH)` 应用到刚加载的默认设置；
   - 不主动写盘：在用户第一次保存设置（或任何通过 `SettingsMutator` 的写入，如接管意图）之前，
     每次启动都会按当时的副屏 CSS 尺寸重新计算；一旦落盘，布局冻结为归一化比例，之后改分辨率按比例缩放；
   - **不做**「分辨率变化后运行时自动重排」——需要时用「恢复默认仪表盘」重新生成。
2. **恢复默认仪表盘**（设置 → 显示页）：
   - 语义：布局 + 外观 + 内置插件顺序 / 启用 + 第三方插件保留；壁纸保留；
   - 事务化：先捕获当前所有已打开设置页的待保存改动 → 在 `SettingsMutator.SaveAndCommit` 的同一草稿里应用
     `DefaultDashboard.Apply` → 落盘 + 提交 → 重建插件状态、刷新已打开页面 → `OnSaved` 应用副作用；
   - 立刻生效（不需要再点「保存」）；失败不留下半应用状态（沿用草稿写盘失败回滚）；
   - 确认弹窗逐项列出会改动什么（布局、外观、内置插件启用与顺序）和保留什么（壁纸、其他插件）。
   - 同时保留「重置为网格」按钮（仅把布局切回固定网格，仍走草稿、点保存生效）。

## 五、配套改动：系统监控插件（sysmon 2.1.1）

默认布局在 1080p 给 sysmon 的高度是 432 卡片 / 约 372 内容区。旧插件的 `is-dense` 阈值是 `h < 300`，
而 4 条遥测车道（双 GPU）带趋势约需 ~425px、不带趋势约需 ~290px → 300~425 之间会出现「既显示趋势又装不下」
的滚动条死区。改动：

- `is-dense` 阈值 `300 → 430`（收趋势阈值必须 ≥ 展开趋势所需高度；宁可 430 以下只显示车道与用量条，也不出滚动条）；
- `.sm-lanes` 增加 `flex: 1 1 auto; justify-content: space-between`：高卡片把车道均匀铺开，避免底部大片空白；
- manifest 版本 `2.1.0 → 2.1.1`；`tests/frontend/sysmon-plugin.test.mjs` 与 docs/design/33 §七 同步。

## 六、回归网

- `tests/ScreenMate.Tests/Settings/DefaultDashboardTests.cs`：各分辨率（1920×1080 / 2560×1080 / 2560×1440 /
  1920×1200 / 1600×900 / 1536×864 / 1366×768 / 1280×720 / 3440×1440 / 阈值 999↔1000 / 竖屏）输出无重叠、
  边界内、整数像素对齐、不低于各插件 `minSize`、profile 选择正确；
- 应用语义：`ApplyFresh` 设置默认外观 / 插件顺序 / 启用内置 / BingDaily 壁纸且幂等；`Apply` 保留壁纸与第三方插件；
  竖屏回退 grid；已有 JSON 外观字段不被默认值改写（反序列化回归）；
- `CardAppearanceTests` 更新默认值断言；`sysmon-plugin.test.mjs` 更新阈值断言；
- 视觉回归：`--layout-shot` 探针（Diagnostics）生成各分辨率截图（`.pi/generated-*` 不进 git）；
- 门禁：`tools/check.ps1`。

## 七、非目标

- 不新增设置 schema 字段（不引入「用户未改默认布局」标记）；
- 不做布局与外观的分离预设库 / 多套系统预设（「内容预设 / 场景」仍是用户自建方案）；
- 不改变自由布局保存、缩放、编辑器既有协议与语义。
