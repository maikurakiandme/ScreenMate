# 25 — 托盘信息区（宿主所有 · 双通道 · 视觉对齐系统气泡）

> 📦 **已归档**（2026-12-03，从 `docs/design/` 移入）——本文不是现行方案，不要照着实现。现行替代见 [docs/README.md 的归档清单](README.md)。

> 2026-12-02。承接 [24 托盘用量浮窗](24-tray-usage-popup.md)：24 解决了「对不齐」，
> 这一版解决三件事——**视觉和行为对齐系统托盘气泡**、**右键菜单不再被遮挡**、
> **托盘从「用量插件的私有 UI」升格为「宿主的信息区，插件只提供内容」**。
>
> ⚠️ **本文的「自绘浮窗」部分已被 [29 托盘信息区回退到系统 tooltip](../design/29-tray-tooltip-fallback.md) 取代**：
> 2026-12-03 回退到系统托盘 tooltip（纯文本），自绘浮窗整套删除。
> **本文保留下来的仍然有效**：内容模型（`TrayInfoSection` / `TrayInfoEntry`）、
> 双通道架构、插件 API（`tray.publish` / `tray.clear`）、品牌色单一来源（manifest `theme`）、
> 宿主硬校验规则。失效的只有「宿主自绘渲染」那部分。

## 结论

- **托盘浮窗改名「托盘信息区」**（`TrayInfoWindow` / `TrayInfoService`）：
  宿主拥有渲染、定位、主题、显隐、分组顺序；**插件只提供结构化条目**。
- **双通道汇入同一个模型**：
  - 通道 A「宿主代取」：宿主自己取数（内置插件 token-usage）→ **正常模式（未接管）也能看到**；
  - 通道 B「插件推送」：插件经新桥方法 `tray.publish` 提交 → 第三方插件也能用这个托盘。
- **品牌色单一来源**：颜色写进插件 manifest 的 `theme` 段，副屏 JS 与宿主 C# 都读它
  （v1.7.1 的托盘色是手写的第二份定义，和副屏对不上——见「根因」）。
- **视觉对齐系统气泡**：系统级 backdrop（Acrylic）+ DWM 圆角 + DWM 阴影 +
  半透明遮罩层（≈88% 白/黑），底边按锚点对齐（溢出区：图标顶边 − 14 DIP；可见区：任务栏顶边 − 4 DIP）。
- **交互对齐系统气泡**：悬停 **500ms** 才出现、移开立即消失；**右键菜单打开期间禁止弹浮窗**。
- 版本：**v1.8.0**（功能级改动，动第二位；发布前单独问用户）。

## 根因（都是实测，不是猜测）

### ① 托盘品牌色与副屏不一致 —— 因为有两份定义

| 位置 | MiniMax | MiMo |
|---|---|---|
| 副屏（`plugins/token-usage/index.js`） | 渐变 `#FF6452 → #9A0010` | **纯色** `#FB8147` |
| 托盘（v1.7.1 `UsagePopupWindow`） | 渐变 `#FF8B6C → #B23A2E` | 渐变 `#FFA570 → #C05A28` |

两处**色值不同、连渐变规则都不同**（副屏 MiMo 是纯色，托盘却成了渐变）。
根因：颜色是**手写常量**，写了两遍，改一处忘一处。
→ 修法不是「把数字改对」，而是**消灭第二份定义**：颜色进 manifest，两边都读。

### ② 右键菜单被浮窗遮挡

`TrayIconController` 在 `_menu.Opening` 里藏了浮窗，但 **250ms 悬停轮询紧接着又把它弹回来**
（光标还停在图标上）→ 浮窗盖在菜单上方，菜单点不动。
→ 修法：菜单可见期间**禁止**浮窗出现（`ContextMenuStrip.Visible`），不是「打开时藏一下」。

### ③④ 视觉/位置与系统气泡不一致

系统托盘气泡的实测值（本机 2880×1800 @200%，物理像素，2026-12-02 采）：

| 项 | 实测 | v1.7.1 托盘 | 差 |
|---|---|---|---|
| 底边位置（溢出区） | **图标顶边 − 28 物理 px（14 DIP）** | 图标顶边 − 12 DIP（24 物理 px） | 位置对不上 |
| 圆角 | DWM 系统圆角 | 10 px（自绘） | 非系统值 |
| 底色 | **半透明**：白 ≈88% 覆盖 | 不透明 `#FF1B2028` | 深色系统下像「贴了块黑布」 |
| 阴影 | DWM 柔和阴影（需 `DwmExtendFrameIntoClientArea` 才画得出来） | 无 | 浮 |
| 文字 | 近黑 `#1A1A1A`，Segoe UI | `#E9EDF3`（深色卡片专用） | 浅色系统下不搭 |

半透明度的反推：同一张气泡压在深色窗口（RGB≈23）上读数 **217**，压在浅绿壁纸（RGB≈217）上读数 **242**
→ 217 = 242·α + 23·(1-α) → **α ≈ 0.88**。
所以系统气泡 = **88% 白 + 12% 背景**（Acrylic 模糊几乎看不出来）。

### ⑤ 架构：托盘是「用量插件的私有 UI」

v1.7.1 里浮窗的 UI 在 App 层、数据管道在 `TokenUsageTrayService`（宿主为 token-usage 专用写的）、
渲染只认「额度窗口」这一种行模型 → 别的插件想用托盘得改宿主代码。
→ 修法：宿主提供**通用信息区 + 通用条目模型 + 通用发布 API**，插件只是数据源。

## 架构

```
       通道 A（宿主代取）                    通道 B（插件推送）
  TokenUsageTrayService                 插件 JS: ctx.bridge.call("tray.publish", …)
   （宿主持密钥，正常模式可用）              （需要仪表盘在跑；权限 tray）
            │                                        │
            └──────────────┬─────────────────────────┘
                           ▼
                 TrayInfoService（Core，纯逻辑）
                 · 按 (来源, 分区) 存分区
                 · 发布 / 清除 / 快照
                           ▼
                 TrayInfoWindow（App，宿主独占）
                 · 材质、圆角、阴影、主题、定位、显隐、分组顺序
```

### 模型（Core，`ScreenMate.Core.Tray`）

```csharp
/// 一条信息 = 一个指标 / 一个额度窗口 / 一行纯文本。
public sealed record TrayInfoEntry(
    string Label,            // 左侧标签："5h" / "周" / "北京"
    double? Percent = null,  // 进度 0..100；null = 不画进度条（纯文本条目）
    string? Text = null,     // 右侧文本："17:14重置" / "26° 多云"
    bool Low = false);       // 低额度强调（整行淡红底 + 红色百分比）

/// 一个分区 = 一个来源的一块内容（MiniMax / MiMo / 天气 …）。
public sealed record TrayInfoSection(
    string SourceId,         // 来源 id（插件 id）
    string SectionId,        // 分区 id（同一来源内唯一）
    string Title,            // 分区标题（厂商名 / "天气"）
    IReadOnlyList<TrayInfoEntry> Entries,
    string? Icon = null,     // 图标文字（emoji）
    string? Accent = null,   // 品牌色 #RRGGBB（圆点 + 进度条）
    string? AccentTo = null, // 渐变终点（可选；没有就是纯色）
    string? Note = null,     // 备注（"旧数据 12:34"）
    bool Low = false);
```

- **通用条目**：没有 `Percent` 就是纯文本条目（天气、倒计时、构建号都能用）。
- **低额度**由插件自己判定（`Low`），宿主只负责着色 —— 宿主不知道「剩余 10%」是什么意思。

### 桥 API（新增，权限 `tray`）

```js
await ctx.bridge.call("tray.publish", {
  sections: [{
    id: "weather",
    title: "天气",
    icon: "🌤",
    accent: "#4C8DFF",
    entries: [{ label: "北京", text: "26° 多云" }]
  }]
});
```

- `tray.clear` —— 清掉本插件已发布的分区（插件卸载/关闭时用）。
- **身份来自桥调用上下文**（宿主侧 `pluginId`），payload 里的字段**不能**指定来源 →
  插件冒名问题仍属已知边界（docs/research/00 R8），但信息区不会因此跨插件串数据。
- 宿主侧硬校验（`TrayInfoParser`，有单测）：分区数 ≤ 8、每分区条目 ≤ 20、
  文本长度 ≤ 64、颜色必须 `#RRGGBB`、百分比钳到 0..100。

### 品牌色单一来源（manifest `theme`）

```json
"theme": {
  "providers": {
    "minimax": { "name": "MiniMax", "accent": "#FF6452", "accentTo": "#9A0010" },
    "mimo":    { "name": "MiMo",    "accent": "#FB8147" }
  }
}
```

- 宿主：`PluginManifest.Theme` → `PluginTheme.Providers`；token-usage 的宿主取数管道按 provider id 取色。
- 副屏：宿主写 `plugins.json` 时带上 `theme` → 页面把 `ctx.theme` 交给插件 →
  `plugins/token-usage/index.js` 读它（读不到才回落到旧常量）。
- 旧 manifest 没有 `theme` 照常加载（只加字段，不改语义）。

## 视觉规范

| 项 | 值 |
|---|---|
| 材质 | `DWMWA_SYSTEMBACKDROP_TYPE = 3`（Transient/Acrylic）；不支持时回退自绘卡片 |
| 圆角 | `DWMWA_WINDOW_CORNER_PREFERENCE = 2`（Round，半径跟系统走） |
| 阴影 | `DwmExtendFrameIntoClientArea` 扩 1px 边框 → DWM 画阴影（**不给就没有阴影**） |
| 遮罩 | 浅色 `#FFFFFF` 88%；深色 `#1C1C1C` 88%（盖在 Acrylic 上 → 与系统气泡同观感） |
| 文字 | 主 `#1F1F1F` / 深色 `#FFFFFF`；次级 `#5E5E5E` / `#C5C5C5` |
| 字体 | `Segoe UI Variable Text` → `Segoe UI` 回落 |
| 底边（图标在**溢出区**） | **图标顶边 − 14 DIP**（系统气泡实测就是 28 物理 px @200%） |
| 底边（图标在**任务栏可见区**） | **任务栏顶边 − 4 DIP**（就贴在任务栏上方；可见区的托盘按钮 UIA 矩形是整条任务栏高度，不能拿它当图标顶边） |
| 水平 | 居中于所属图标（同系统气泡） |

> **实现约束**：`AllowsTransparency` 必须**关掉** —— 分层窗口不支持系统 backdrop，
> 圆角改由 DWM 裁剪，阴影靠 `DwmExtendFrameIntoClientArea` 扩 1px 边框换（不给就没有阴影）。

## 交互规范

- **悬停 500ms 才出现**（同系统气泡），移开立即收起。
- **右键菜单打开期间不弹浮窗**（菜单可见 → 悬停逻辑直接跳过）。
- 浮窗不抢焦点、不进任务栏/Alt+Tab、鼠标点击穿透（沿用 v1.7.1）。
- 有数据时 `NotifyIcon.Text` 置空（避免系统提示与浮窗两份信息重叠）。

## 实现落点

| 层 | 文件 | 职责 |
|---|---|---|
| Core | `Tray/TrayInfoEntry.cs` | 条目模型（通用：可无进度条） |
| Core | `Tray/TrayInfoSection.cs` | 分区模型 |
| Core | `Tray/TrayInfoService.cs` | 分区注册/发布/清除/快照（线程安全） |
| Core | `Tray/TrayInfoParser.cs` | `tray.publish` 的 JSON → 分区（含硬校验） |
| Core | `Usage/UsageSectionMapper.cs` | token-usage 的 provider → 分区（品牌色取自 theme） |
| Core | `Usage/TrayUsageFormatter.cs` | 保留百分比/重置文案/摘要（不再产出行模型） |
| Plugins | `PluginTheme.cs`、`PluginManifest.cs` | manifest `theme` 段解析 |
| App | `Tray/TrayInfoWindow.xaml(.cs)` | 通用信息区渲染 + 系统材质（取代 `UsagePopupWindow`） |
| App | `Tray/TrayIconController.cs` | 悬停延迟、菜单互斥、底边对齐定位 |
| App | `Tray/TrayIconLocator.cs` | 追加 `GetAnchor`（图标在任务栏 / 溢出区 → 两种锚点规则） |
| App | `Tray/TokenUsageTrayService.cs` | 通道 A：取数 → 发布分区 |
| App | `Hosting/PluginBridge.cs` | 通道 B：`tray.publish` / `tray.clear` |
| App | `Hosting/DashboardHost.cs` | `plugins.json` 带出 `theme` |
| 前端 | `src/frontend/js/dashboard.js` | `ctx.theme` 透传给插件 |
| 插件 | `plugins/token-usage/{manifest.json,index.js}` | 品牌色改读 theme |
| 示例 | `examples/plugins/tray-demo/` | 通道 B 的可运行示例（也是真机验证载体） |

## 验证（2026-12-02 真机）

真机：2880×1800 @200%，ScreenMate 图标在**溢出区**（`TopLevelWindowForOverflowXamlIsland` 面板里）。

- **底边对齐**：系统气泡底边实测 **1322**（图标顶边 1350 − 28）；我们的浮窗底边 **1320** → 差 1 物理 px（1 DIP）✓
- **材质**：Acrylic 生效（背景隐约透出）+ DWM 圆角 + **DWM 阴影在**（卡片下方 1320→1338 有渐深的阴影带）✓
- **品牌色**：MiniMax 渐变（`#FF6452→#9A0010`）、MiMo **纯色** `#FB8147` —— 与副屏卡片同源 ✓
- **右键菜单**：右键托盘图标 → 菜单完整可见，浮窗**不出现** ✓（v1.7.1 会盖住菜单）
- **悬停延迟**：落上图标 300ms 时不弹，≈750ms 弹出（500ms 延迟 + 250ms 轮询粒度）✓
- **通道 B**：装 `tray-demo` 示例插件 → 接管后悬停托盘，浮窗里出现「本机时间」分区
  （纯文本条目「现在 10:12:03」+ 带进度条条目「分钟 12%」两种都正常，跨分区列对齐）✓
- **通道 A**：正常模式（未接管）也有 MiniMax / MiMo 分区（真实数据）✓
- 单测：502 项全过（新增 `TrayInfoService` / `TrayInfoParser` / `UsageSectionMapper` 用例）。
- 冒烟后已把正式实例拉回，测试用的示例插件已从用户插件目录移除。

## 未做 / 已知取舍

- **正常模式（未接管）没有第三方插件的信息**：仪表盘不跑，插件 JS 不执行（用户已知并接受）。
- **通道 B 没有跨进程缓存**：正常模式看不到上次接管时推送的内容。
- **圆角半径交给 DWM**（系统的窗口圆角），系统气泡自己用更小的半径 —— 差一点点，
  不为它上 `SetWindowRgn`（会毁掉 DWM 阴影）。
- **托盘信息区不支持富文本/图标资源**：只支持 emoji 图标文字 + 纯色/渐变。
