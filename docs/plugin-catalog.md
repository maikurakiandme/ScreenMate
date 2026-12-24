# ScreenMate 插件目录

> 能装到副屏上的插件清单，以及「怎么装」「怎么把自己写的插件发出去」。
> **插件规范（唯一权威）见 [docs/design/42-plugin-standard.md](design/42-plugin-standard.md)**；
> API 细节见 [docs/design/02-plugin-api-v1.md](design/02-plugin-api-v1.md)。
> 供给侧的历史方案见 [docs/archive/16-plugin-supply.md](archive/16-plugin-supply.md)（随包示例插件已退役）。

## 装插件的方式

| 方式 | 适用 | 步骤 |
|---|---|---|
| **导入插件…** | 别人发来的插件包（`.ScreenMate` 或 zip） | 设置 → 插件 →「导入插件…」→ 选文件 |
| **双击安装** | `.ScreenMate` 专有格式的包 | 直接双击文件（已有实例在跑时会自动装好并提示） |

装完插件会立刻出现在副屏仪表盘上；不想要了，在设置 → 插件 → 该插件 →「卸载」。

## 内置插件（随程序发布，开箱可用）

| 插件 | 做什么 | 要配置吗 |
|---|---|---|
| 🕐 时钟 | 时钟 + 日期 + 秒窗（机械翻页 / 极简大字两种样式） | 可选外观样式、可切 12/24 小时制、开关秒窗 |
| 📅 月历 | 桌面纸质月历：今日大号日期 + 整月网格 + 节日与公休日 + 农历 | 可选每周起始日（周日 / 周一）、独立开关节日与公休日 / 农历显示 |
| 📈 系统监控 | CPU / 内存 / 温度 / 风扇 / 每块 GPU（占用率·显存·温度·功耗），遥测车道 + 30 次趋势 | 不用 |
| 🌤 天气 | 天气与温度 | 填城市（走公开接口，无需密钥） |
| 💰 Token 用量 | 7 家国内厂商的额度 / 余额账本（剩余 %、配速条、重置倒计时）；悬停托盘图标也能看用量 | 填订阅 Key（由本机 DPAPI 代持；设置里只列在用的厂商，需要时从下拉框添加）；托盘里的用量提示可在插件设置里关 |

## 自己写一个插件发出去

三步：

**① 写**

```
my-plugin/
├── manifest.json   # 必填：id / name / version / apiVersion / entry / author / license /
│                   #       description / iconGlyph / category / size / minSize / permissions …（见规范 42）
├── index.js        # 必填：插件逻辑（用 IIFE 包裹，ScreenMate.register({ init(ctx) {...} })）
└── style.css       # 可选：只用设计 token，不写颜色字面量
```

最快的起点：设置 → 插件 →「打开模板目录」，复制 `plugin-template` 改。
写的时候注意这些硬规矩（完整清单与能力表见 [docs/design/42-plugin-standard.md](design/42-plugin-standard.md)）：

- 脚本用 `(function () { ... })();` 包起来，状态挂在注册对象实例上（重挂 = 全新实例）；
- 定时器用托管版 `ctx.setInterval` / `ctx.clearInterval`（页面遮挡自动暂停；门禁禁止裸 `setInterval`）；
- 响应式：声明 `minSize`，宽度用 `@container`、高度/紧凑态用 `onSizeChanged`；
- 颜色：CSS 用设计 token；品牌/数据色写进 manifest 的 `theme.providers`，用 `ctx.theme` 读（JS/CSS 里不许写颜色）
- 缓存/轻量状态用 `ctx.storage`（按插件隔离），**不要用 `localStorage`**；
- 网络只走 `ctx.bridge.call("net.fetch", …)`（manifest 声明 `net`）；
- 需要密钥时**不要**把 Key 写进插件设置（那是明文 JSON），
  也不要在插件里直接带 Key 请求（别的插件能伪造你的 pluginId）——
  正确做法见 [docs/design/12-token-usage-plugin.md](design/12-token-usage-plugin.md)；
- 仓库内插件跑 `python tools/check-plugins.py` 自查（已接入 `tools\check.ps1`）。

**② 打包**

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\package-plugin.ps1 -Path <插件目录>
```

产出 `dist\plugins\<id>_plugin-<version>.ScreenMate`（`manifest.json` 在包根；内容仍是 zip 容器）。
脚本会校验 id、`apiVersion`、入口文件存在、跑一遍插件规范门禁（`tools/check-plugins.py`），并排除 `.git` / `node_modules` 等杂物。

**③ 发**

把 zip 放到任何能让人下载到的地方（GitHub Release、网盘、IM 里发文件都行），
告诉对方「设置 → 插件 →『导入插件…』→ 选这个包」；把 `.ScreenMate` 文件发过去的话，对方双击就能装。

## 往托盘里放信息（`tray.publish`）

托盘（悬停任务栏里的 ScreenMate 图标弹出的**系统提示**）是**宿主的能力**：
宿主负责排版、预算、显示顺序；**插件只负责内容**。
所以插件不能自己画窗口，只能提交结构化条目，宿主统一排成文字行。

> 系统提示是纯文本，**画不出颜色和图标** → `accent` / `icon` 字段会被忽略（不影响副屏卡片）。
> 另外提示总长上限 127 字符，放不下的内容会被丢掉。

**① manifest 声明权限**

```json
{
  "id": "my-plugin",
  "permissions": ["tray"],
  "theme": {
    "providers": {
      "mykey": { "name": "我的数据", "accent": "#4C8DFF" }
    }
  }
}
```

- `theme.providers` 是**品牌色的唯一来源**：副屏卡片和托盘读同一份，两边不会各画各的。
  `accentTo` 写了就是渐变（`{"accent":"#FF6452","accentTo":"#9A0010"}`），不写就是纯色。
  老 manifest 没有 `theme` 照常加载。

**② 发布内容**

```js
await ctx.bridge.call("tray.publish", {
  sections: [{
    id: "mykey",                       // 本插件内唯一
    title: "我的数据",                  // 分区标题
    icon: "📈",                        // 可选
    accent: "#4C8DFF",                 // 品牌色（也可以直接用 ctx.theme 里的那份）
    entries: [
      { label: "额度", percent: 43, text: "17:14重置" },  // 带进度条
      { label: "北京", text: "26° 多云" }                   // 纯文本（没有进度条也行）
    ],
  }],
});
```

清掉自己的内容：`await ctx.bridge.call("tray.clear", {})`。

**③ 规矩（宿主强制）**

- 一次发布 = 本插件的**全量**分区（宿主整体替换，不会留上次的残影）；
- 来源 id 由宿主按调用身份确定，payload 里不能指定别人的来源；
- 上限：分区 ≤8、每分区条目 ≤20、文本 ≤64 字、颜色必须 `#RRGGBB`、百分比钳到 0..100；
- 条目可选 `elapsedPercent`（0..100，周期时间进度）：写了就在进度条里插一个 `|` 标时间进展
  （例：`{ label: "5h", percent: 43, elapsedPercent: 37, text: "17:14重置" }`）。

**已知边界**：托盘提示需要仪表盘在跑（接管副屏时才有 WebView2），
所以**未接管副屏时插件推的内容不会出现**——正常模式下托盘里只有宿主自己取到的数据
（比如内置的 Token 用量）。完整规则见 [docs/archive/25-tray-info-panel.md](archive/25-tray-info-panel.md)。

## 目录维护约定

- **插件 id 全局唯一**：小写字母/数字/点/横线/下划线，且不以符号开头；
- **内置 id 是保留 id**：用户插件不能与内置插件同名（否则能顶掉内置插件的密钥声明）；
- 插件目录里的插件都要**能独立运行**：不依赖别的插件、不需要密钥；
- 新增**内置**插件 = 在 `plugins/<id>/` 放一个目录 + 在本页表格加一行（内置插件随包发布、不可卸载）。
