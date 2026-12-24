# 02 插件 API v1（契约草案）

> 状态：**已确认**（v1 信任模型 = 本地即信任、无沙箱，随 01-v1-architecture 决议）。本文是契约文档，视角是插件开发者。
> **插件规范唯一权威 = [42-plugin-standard.md](42-plugin-standard.md)**（2026-12-16）：manifest 必填项、能力白名单、
> 动态响应 / 弹性布局、深浅色与主题、安全边界都以 42 为准；本文补充事件、桥方法表与示例。
> 形态决策依据调研报告 02：Web 模块（JS/HTML/CSS），照 MagicMirror² 成熟形态；不暴露引擎细节（双引擎解耦）。

## 插件形态

一个插件 = 一个目录：

```
clock/
├── manifest.json     # 声明（必须）
├── index.js          # 入口模块（必须）
├── style.css         # 样式（可选）
└── icon.png          # 图标（可选）
```

- 运行环境：仪表盘页（单 WebView2）内的 JS 模块，**无原生代码**。
- **卡片外壳由宿主渲染**（2026-12-10 起）：卡片头（图标 + 标题）与空 / 加载 / 错误态都是宿主的，
  插件拿到的是**卡片内容区**（`ctx.root`）—— 插件只填内容，不要自己画标题栏或外框（规范见 docs/design/40 §7）。
- 信任模型：v1 本地安装即可信（与 MagicMirror² 相同取舍）；iframe 沙箱列为后续加固项。
- **脚本必须自包含**：所有插件脚本跑在同一个全局作用域，顶层 `let/const` 重名会让后加载的脚本整体解析失败
  （实测：clock 与 sysmon 都声明 `let timer` → sysmon 静默不执行）。
  约定：入口脚本用 IIFE 包裹 `(function () { ... })();`，变量只在闭包内可见。

## manifest.json

```json
{
  "id": "clock",
  "name": "时钟",
  "icon": "🕒",
  "description": "副屏时钟，可切换 12 / 24 小时制",
  "version": "1.0.0",
  "apiVersion": 1,
  "entry": "index.js",
  "style": "style.css",
  "size": { "w": 2, "h": 1 },
  "settings": [
    { "key": "format24h", "type": "boolean", "label": "24 小时制", "default": true },
    { "key": "city", "type": "string", "label": "城市（留空用本机时区）", "default": "" }
  ],
  "permissions": ["time"]
}
```

- `id`：唯一，小写-短横线；`apiVersion`：插件 API 主版本，不匹配拒载并提示。
- `size`：网格占用（见「布局」）。`settings`：宿主据此渲染设置表单并持久化。
- `minSize`（可选，2026-12-13 新增）：`{ "w": 120, "h": 80 }`（**CSS 像素**）。自由布局里缩小这张卡片时
  不得小于它（与内容自然高度取较大值）；缺省只按内容尺寸下限。
- `permissions` v1 能力白名单：`time` / `system-stats` / `net`（网络代理）/ `none`。
  宿主按此校验桥调用：无权调用直接返回错误（`插件缺少权限：xxx`）。
- `secrets`（可选）：插件需要的密钥声明（详见「密钥与宿主代持」）。老 manifest 没有这个字段照常加载。
- **规范元信息（文档 42 门禁要求必填，解析层向后兼容可缺省）**：`author` / `license` / `category` /
  `tags?` / `homepage?` / `minAppVersion?` / `minSize`（必填）与 `permissions`（必填，没有写 `[]`）。
  `version` 必须是三段式 semver；`entry` / `style` 必须是插件根内安全相对路径。
- `iconGlyph`（必填，2026-12-10 新增，**推荐**）：Segoe Fluent Icons 的四位十六进制码位（如 `"E787"`）。
  宿主 chrome（设置窗口导航、插件页、插件列表）与副屏卡片头都用它渲染**单色图标**；
  码位必须先渲染验证并登记到 `tools/design/icon-glyphs.json`（规范见 docs/design/40 §4）。
- `icon` / `description`（可选，2026-11-28 新增）：一个图标文字（建议 emoji）与一句话说明，
  **仅作为没有 `iconGlyph` 时的兼容回退**（宿主 chrome 不混排 emoji），
  设置窗口用它把插件区分开（图标 + 名称 + id + 版本 + 说明）。缺省照常加载，
  插件 API 版本不变（只加字段，不改语义）。

## 注册与生命周期

```js
ScreenMate.register({
  init(ctx) {},                 // 必须：构建 DOM 到 ctx.root；只做构建，不做定时器
  start() {},                   // 挂载到仪表盘后
  onSettingsChanged(settings) {},
  onSizeChanged({ w, h }) {},   // 卡片尺寸变化（自适应布局）
  onInputModeChanged(mode) {},  // 'locked' | 'unlocked'
  onVisibilityChanged(visible) {}, // 壁纸/内容页切换导致模块被盖住时（后台暂停策略配合用）
  onAppearanceChanged(a) {},    // 外观快照变化（性能档位 / 减少动效 / 高对比度 / 配色）
  dispose() {}                  // 清理定时器/监听
});
```

- `init(ctx)` 必须提供；**状态放注册对象实例上**（重挂 = 全新实例，不要用文件顶层可变状态）。
  `start()` 之后宿主会把当前状态补发一遍（尺寸 / 外观 / 输入模式 / 可见性），回调要能任意时刻被调用。
- `ctx.root`：宿主提供的容器元素（在卡片自己的**独立源 iframe** 文档里），插件把 DOM 放进去；宿主负责网格定位与尺寸。
- `ctx.settings`：当前设置快照；`ctx.size`：当前格子像素尺寸（**会随卡片缩放 / 自由布局拖动实时更新**，变化时调 `onSizeChanged`）。
- `ctx.plugin`：`{ id, name, version }`；`ctx.appearance`：`{ performanceTier, reducedMotion, highContrast, colorScheme }`
  （`colorScheme` 恒为 `'dark'`：副屏是恒定深色玻璃层，详见文档 42 §五）。
- `ctx.storage`：`get(key)` / `set(key, value)` / `remove(key)`（Promise，JSON 值；按插件分文件、
  单值 ≤16KB / 总量 ≤128KB），**不要用 `localStorage`**（全插件共享）。
- `ctx.setInterval(fn, ms)` / `ctx.clearInterval(handle)`：**托管定时器**（全页一个调度器；页面被遮挡时宿主自动暂停，恢复后不补跑）。
  新插件一律用它，不要在插件里裸调 `setInterval`。
- `ctx.light.set({ color, intensity, radius, falloff })` / `ctx.light.clear()`：注册 / 清掉**自己的氛围光源**
  （宿主画光场并照亮附近卡片；同时最多 4 个光源；省电档自动关闭）。不能改别的卡片。
  颜色同样不写死：放 manifest 的 `theme.providers`（如光色），插件里用 `ctx.theme` 读。
- **隔离（R8，2026-12-16）**：插件在独立源 iframe 里运行（样式 / DOM / 全局对象 / 存储都不与宿主或别的插件共享）；脚本在独立作用域里执行
  （顶层声明不会泄漏到页面全局）。设计 token（`var(--space-16)` 等）用 CSS 自定义属性从宿主继承，照旧可用。
- **自适应**：内容容器带 `container-type: inline-size` → 插件 CSS 可用 `@container (max-width: …)`；
  高度方向用 `ctx.size` / `onSizeChanged`。

## 数据桥

传输：`window.chrome.webview.postMessage` JSON 消息 `{ type, payload, id? }`；SDK 封装为 Promise：

```js
const stats = await ctx.bridge.call('system.stats');
```

v1 方法表（宿主实现）：

| 方法 | 权限 | 说明 |
|---|---|---|
| `time.now()` | time | 服务器/本机时间（通常直接用 `Date` 即可） |
| `system.info()` | system-stats | 主机名、OS 版本、显示器列表 |
| `system.stats()` | system-stats | 系统状态快照：**CPU / 内存 / 温度 / 风扇 / 每块 GPU**（结构见 docs/design/33）；采样在宿主后台完成，返回的是上一轮结果 |
| `net.fetch(url, opts)` | net | 受控网络代理（用户可在全局设置禁用）；协议/内网/超时/体积边界见 docs/design/04-plugin-ecosystem.md |
| `secrets.list()` | net | 本插件声明的密钥的**元信息**（是否已配置、更新时间）；**永不含明文** |
| `net.fetchSecret(opts)` | net | 宿主带密钥发请求（`{secret, url, method?, headers?, body?, timeoutMs?, authHeader?, authPrefix?}`）；插件拿不到密钥本身 |
| `settings.get()` / `settings.set(patch)` | 无 | 读写本插件设置（触发 onSettingsChanged） |
| `storage.get({key})` / `storage.set({key,value})` / `storage.remove({key})` | 无 | 插件私有键值存储（`ctx.storage` 封装；按插件隔离、容量上限） |
| `ui.setSize(w, h)` | 无 | 运行时申请调整网格占用 |
| `tray.publish({sections})` | tray | 往**托盘提示**发布内容（悬停托盘图标时显示）；宿主强制校验上限，详见 docs/archive/25 + 29 |
| `tray.clear()` | tray | 清掉本插件在托盘提示里的内容 |
| `log(...)` | 无 | 进插件日志 |

- 桥调用会自动带上调用方插件身份（`pluginId`）：宿主用 `ctx.bridge.scoped(pluginId)` 生成的桥，
  插件自己用 `ScreenMate.bridge.call` 时请自行带上 `pluginId`，否则权限与设置读写拿不到身份。

### 托盘提示（v1.8 新增，v1.9 回退为系统 tooltip）

托盘是**宿主的能力**：宿主负责排版、预算、显示顺序；插件只提供**内容**（结构化分区）。
完整规则与例子见 `docs/archive/25-tray-info-panel.md` 与
`docs/design/29-tray-tooltip-fallback.md`。

```js
await ctx.bridge.call("tray.publish", {
  sections: [{
    id: "clock", title: "本机时间", icon: "🕒", accent: "#4C8DFF",
    entries: [{ label: "现在", text: "12:30:00" }],
  }],
});
```

- manifest 要声明 `"permissions": ["tray"]`。
- **来源 id 由宿主按桥调用身份确定**，payload 不能指定别人的来源。
- 一次发布 = 本插件的**全量**分区（宿主整体替换，不留残影）。
- 宿主硬上限：分区 ≤8、每分区条目 ≤20、文本 ≤64 字、颜色必须 `#RRGGBB`、百分比钳到 0..100。
- 条目可选字段 `elapsedPercent`（0..100，周期时间进度）：报了就画在条形里（`|`），不报就不画。
- **纯文本提示画不出颜色与图标** → `accent` / `icon` 被忽略（v1.9 起；副屏卡片仍读 `theme`）。

### 品牌主题（manifest `theme`）

品牌色**只有一份来源** = manifest 的 `theme.providers`；宿主把它透传给插件（`ctx.theme`），
副屏卡片与托盘信息区读同一份，避免两边各写一份常量又对不上（docs/archive/25 根因①）。

```json
"theme": { "providers": { "minimax": { "name": "MiniMax", "accent": "#FF6452", "accentTo": "#9A0010" } } }
```

`accentTo` 是渐变终点（不写就是纯色）。老 manifest 没有 `theme` 照常加载。

宿主 → 插件事件：`settingsChanged` / `inputModeChanged` / `visibilityChanged` / `theme`；
外观相关状态走 `onAppearanceChanged`（`ctx.appearance`）。插件自己的刷新用 `ctx.setInterval` 托管定时器——
页面被遮挡时宿主自动暂停，恢复后不补跑；不需要自己再写 `setTimer` 或空转判断。

## 密钥与宿主代持（v1.1 新增）

插件需要用户填 API Key 时，**不要**把 Key 存进插件设置（那是明文 JSON），也不要自己带着 Key 调 `net.fetch`
（插件跑在同一个 WebView 页面里，`pluginId` 由插件自己声明，别的插件能伪造它读走你的 Key）。

正确做法：manifest 里声明 `secrets[]`，宿主代持，插件只拿得到查询结果。

```json
"secrets": [
  {
    "key": "minimaxKey",
    "label": "MiniMax 订阅 Key",
    "consoleUrls": [{ "label": "国内控制台", "url": "https://platform.minimax.cn/console/plan" }],
    "probeUrl": "https://www.minimax.cn/v1/token_plan/remains",
    "hosts": ["www.minimax.cn", "api.minimax.cn"],
    "urlPrefixes": ["https://www.minimax.cn/v1/token_plan/"]
  }
]
```

- `key`：插件用它向宿主请求「带密钥的请求」；
- `label`：设置窗口里显示的名字；
- `consoleUrls` / `consoleUrl`：去哪拿这个密钥（设置窗口的「打开控制台」按钮）；
- `probeUrl`：「测试连接」用的探测地址（可省）；
- `hosts`：**带密钥请求的域名白名单**（精确匹配，忽略大小写）——不在名单里的域名宿主直接拒绝，
  防止插件把 Key 外传到自己的服务器；
- `urlPrefixes`（可选，2026-11-28 新增）：**带密钥请求的 URL 前缀白名单**。
  声明后宿主强制要求请求 URL 命中前缀，否则拒绝。
  **为什么要它**：当前架构下插件身份无法验证（同一个页面里，插件可以伪造别的插件 id），
  只给域名白名单意味着「拿到这个 Key 就能请求该域名下的任意路径」；
  收紧到前缀后，能被冒用的面从「整站」缩到「明确的几个接口」。
  未声明时回退到 `hosts` 的域名级判定（兼容旧插件）。

宿主侧行为（详见 docs/design/12-token-usage-plugin.md）：

- 密钥用 DPAPI(CurrentUser) 加密，存 `%APPDATA%\ScreenMate\secrets\<pluginId>.json`；
- 设置窗口渲染掩码输入框（显示/隐藏 + 打开控制台 + 测试连接 + 清除）；
- `secrets.list` 只回 `{key, label, configured, updatedAt}`；
- `net.fetchSecret` 由宿主注入 `Authorization: Bearer <secret>`（可用 `authHeader`/`authPrefix` 换），
  并强制 https + 域名白名单 + 仅内置插件可用 + URL 前缀白名单（声明了就必须命中）+
  频率上限（默认 30 次 / 10 分钟，超限直接拒绝）。

```js
const secrets = await ctx.bridge.call("secrets.list");
if (secrets.some((s) => s.key === "minimaxKey" && s.configured)) {
  const res = await ctx.bridge.call("net.fetchSecret", {
    secret: "minimaxKey",
    url: "https://www.minimax.cn/v1/token_plan/remains",
  });
}
```

## 布局

- 仪表盘 = **4 列自适应行**的 CSS 网格；插件按 `size.w/h` 占格；顺序与显隐在设置界面配置。
- 拖拽编辑不进 v1；`ui.setSize` 允许插件运行时微调。

## 输入与过界（R6）

- `locked`（默认）：光标在主屏，插件 DOM 收不到指针事件。**插件不得把关键信息藏在 hover/click 后面**。
- `unlocked`（过界手势生效期间）：指针事件正常到达插件 DOM，可做轻交互（点击、滚动）。
- v1 不提供输入转发 API；插件不需要（也不应该）自己处理光标锁定。

## 设置

- `manifest.settings` 声明 → 宿主设置界面渲染表单 → 存 `%APPDATA%\ScreenMate\plugin-settings\<id>.json`。
- 变更即推送 `onSettingsChanged`；`settings.set(patch)` 反向写入同一存储。
- 设置项类型：`boolean` / `string` / `number` / `select`（`options` 数组）。

## 插件清单的加载方式

- 宿主扫描内置目录（随包 `web\plugins\`）与用户目录（`%APPDATA%\ScreenMate\user-plugins\`），
  把可用插件写成 `%APPDATA%\ScreenMate\web-data\plugins.json`；
- 仪表盘页加载时 fetch 该文件（虚拟主机 `screenmate.data.local`，允许跨域）→ 逐个加载插件；
- 启用/禁用变化只需重写这个文件并重载仪表盘，不需要重启 WebView2。

## 5 分钟写出你的第一个插件

随包有现成模板：`templates\plugin-template\`（设置 → 插件 → 「打开模板目录」可直接打开）。

1. 复制 `plugin-template` 文件夹，改成你的插件名；
2. 改 `manifest.json` 里的 `id`（小写字母/数字/横线，不能重名）与 `name`；
3. 改 `index.js` 里的显示内容（记得整个脚本用 IIFE 包起来）；
4. ScreenMate → 设置 → 插件 → 「从目录安装…」→ 选这个文件夹 → 完成。

最小可用插件长这样：

```js
(function () {
ScreenMate.register({
  init: function (ctx) {
    ctx.root.innerHTML = '<div class="hello">你好</div>';
  },
  start: function () {},
  dispose: function () {},
});
})();
```

三条硬规矩（踩过的坑；完整清单见 [42-plugin-standard.md](42-plugin-standard.md)）：

- **脚本用 IIFE 包裹**并调用 `ScreenMate.register({ init(ctx) {...} })`；状态挂在实例上；
- **定时器用托管版**：`ctx.setInterval` / `ctx.clearInterval`（宿主统一暂停/恢复）；**门禁禁止裸 `setInterval`**；
- **样式自包含、颜色只用 token**：插件 CSS 只在自己的 iframe 文档内生效；品牌/数据色放 manifest 的 `theme.providers`；
  JS 与 CSS 里都不写颜色字面量；文本（设置/网络/存储）拼 HTML 前先转义；
- **不要把关键信息藏在交互后面**：默认锁定态光标到不了副屏，需要点击的控件要在解锁（按住 Alt）时才有意义。

## 限制（v1 不提供）

- 无文件系统/注册表/进程控制；无原生代码；无插件间直接调用（可后续经宿主事件总线扩展）；
- 网络仅经 `net.fetch` 代理且可被用户全局禁用；不做在线分发与更新；
- 安全边界与插件隔离（R8 已落地：每插件独立源 iframe + 宿主按消息来源判定身份）见 [42 §七](42-plugin-standard.md) 与 [docs/archive/11-plugin-market.md](../archive/11-plugin-market.md) §6.2。

## 示例：时钟插件（骨架）

```js
// manifest.json 见上
// index.js
function render(ctx, el) {
  el.textContent = new Date().toLocaleTimeString([], {
    hour12: !(ctx.settings && ctx.settings.format24h),
  });
}

ScreenMate.register({
  init(ctx) {
    this.ctx = ctx;
    ctx.root.innerHTML = `<div class="clock"></div>`;
    this.el = ctx.root.querySelector('.clock');
  },
  start() {
    render(this.ctx, this.el);
    // 托管定时器：页面被遮挡时宿主自动暂停，恢复后不补跑（docs/research/10）。
    this.timer = this.ctx.setInterval(() => render(this.ctx, this.el), 1000);
  },
  onSettingsChanged(settings) {
    this.ctx.settings = settings;
    render(this.ctx, this.el);
  },
  dispose() { if (this.timer) this.ctx.clearInterval(this.timer); }
});
```

## 版本与兼容

- `apiVersion` 主版本不符 → 拒载；同主版本内 API 只增不改不删；
- 宿主升级保留插件设置；manifest 新增可选字段向后兼容。
