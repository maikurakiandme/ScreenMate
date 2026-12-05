# ScreenMate 插件目录

> 能装到副屏上的插件清单，以及「怎么装」「怎么把自己写的插件发出去」。
> 设计背景见 [docs/design/16-plugin-supply.md](design/16-plugin-supply.md)，
> 插件 API 见 [docs/design/02-plugin-api-v1.md](design/02-plugin-api-v1.md)。

## 装插件的三种方式

| 方式 | 适用 | 步骤 |
|---|---|---|
| **一键装示例** | 随程序附带的示例插件 | 设置 → 插件 → 底部「示例插件」区 → 点「安装」 |
| **导入 zip** | 别人发来的插件包 | 托盘右键「导入插件…」→ 选 `.zip` |
| **从目录安装** | 自己电脑上还没打包的插件文件夹 | 设置 → 插件 →「从目录安装…」→ 选文件夹 |

装完插件会立刻出现在副屏仪表盘上；不想要了，在设置 → 插件 → 该插件 →「卸载」。

## 内置插件（随程序发布，开箱可用）

| 插件 | 做什么 | 要配置吗 |
|---|---|---|
| 🕐 时钟 | 大号时钟 + 日期 | 不用 |
| 📅 月历 | 当月日历 | 不用 |
| ⏳ 倒数日 | 距离某个日子还有几天 | 不用 |
| ✅ 待办 | 清单（按住 Alt 可勾选/新增） | 不用 |
| 📈 系统监控 | CPU / 内存 / 温度 / 风扇 / 每块 GPU（占用率·显存·温度·功耗） | 不用 |
| 🌤 天气 | 天气与温度 | 填城市（走公开接口，无需密钥） |
| 💰 Token 用量 | MiniMax / MiMo 额度与重置倒计时；悬停托盘图标也能看用量 | 填订阅 Key（由本机 DPAPI 代持）；托盘里的用量提示可在插件设置里关 |

## 示例插件（随程序发布，点一下就能装）

这几个是**示例**：代码短、注释全，专门用来演示插件 API 的几种典型用法。
装在副屏上也是真能用的，不是摆设。

| 插件 | 演示什么 | 要配置吗 |
|---|---|---|
| 🍅 番茄钟 | 计时状态持久化（`settings.set`）+ 副屏交互 + 定时器收尾 | 不用（时长可改） |
| 📝 速记 | 副屏上直接输入并保存 | 不用 |
| 💬 每日一句 | `net.fetch` 联网取数 + 缓存 + 断网降级 | 不用（走公开接口） |
| 🪟 托盘提示演示 | `tray.publish` 往**托盘提示**里发布内容（悬停任务栏里的 ScreenMate 图标可见） | 不用 |

> 示例插件**不需要任何 API Key**——这是刻意约束：装完就能用。

## 自己写一个插件发出去

三步：

**① 写**

```
my-plugin/
├── manifest.json   # 必填：id / name / version / apiVersion / entry
├── index.js        # 必填：插件逻辑（必须用 IIFE 包起来）
└── style.css       # 可选
```

最快的起点：设置 → 插件 →「打开模板目录」，复制 `plugin-template` 改。
写的时候注意三件事（模板 README 里也有）：

- 脚本必须用 `(function () { ... })();` 包起来——所有插件共用同一个页面作用域，
  顶层 `let/const` 重名会让后加载的插件**静默失效**（不报错，就是不工作）；
- 定时器要在 `onVisibilityChanged(false)` 时停掉，别让副屏看不见时还在空转；
- 需要密钥时**不要**把 Key 写进插件设置（那是明文 JSON），
  也不要在插件里直接带 Key 请求（别的插件能伪造你的 pluginId）——
  正确做法见 [docs/design/12-token-usage-plugin.md](design/12-token-usage-plugin.md)。

**② 打包**

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\package-plugin.ps1 -Path <插件目录>
```

产出 `dist\plugins\<id>-<version>.zip`（`manifest.json` 在包根）。
脚本会校验 id、`apiVersion`、入口文件存在，并排除 `.git` / `node_modules` 等杂物。

**③ 发**

把 zip 放到任何能让人下载到的地方（GitHub Release、网盘、IM 里发文件都行），
告诉对方「ScreenMate → 托盘右键『导入插件…』→ 选这个 zip」。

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
- 上限：分区 ≤8、每分区条目 ≤20、文本 ≤64 字、颜色必须 `#RRGGBB`、百分比钳到 0..100。

**已知边界**：托盘提示需要仪表盘在跑（接管副屏时才有 WebView2），
所以**未接管副屏时插件推的内容不会出现**——正常模式下托盘里只有宿主自己取到的数据
（比如内置的 Token 用量）。完整规则见 [docs/archive/25-tray-info-panel.md](archive/25-tray-info-panel.md)。

## 目录维护约定

- **插件 id 全局唯一**：小写字母/数字/点/横线/下划线，且不以符号开头；
- **内置 id 是保留 id**：用户插件不能与内置插件同名（否则能顶掉内置插件的密钥声明）；
- 插件目录里的插件都要**能独立运行**：不依赖别的插件、不需要密钥；
- 新增示例插件 = 在 `examples/plugins/<id>/` 放一个目录 + 在本页表格加一行。
