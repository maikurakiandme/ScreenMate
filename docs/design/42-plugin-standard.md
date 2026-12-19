# 42 插件规范（v1，`apiVersion: 1`）

> 状态：**现行**（2026-12-16 制定）。**插件相关规范唯一权威**——开发插件、审查插件、
> 以及后续开放插件市场时的准入标准都以本文为准；[02 插件 API v1](02-plugin-api-v1.md) 是同一契约的
> 开发视角细节（事件、桥方法表、示例），两者冲突时以本文为准。
>
> 工程落点：宿主强制校验 = `src/ScreenMate.Plugins/PluginManifest.cs` + `PluginStandard.cs` +
> `PluginInstaller.cs`；仓库内插件/模板的静态门禁 = `tools/check-plugins.py`（已接入 `tools/check.ps1`）；
> 设计门禁续用 `tools/check-design.py`（颜色 / 尺寸 / 图标码位）。**改规范先改本文，再改代码与门禁。**

## 结论先行（插件作者只需记住这 10 条）

1. 插件 = 一个目录：`manifest.json`（必须）+ `index.js`（必须）+ `style.css`（可选）+ 本地资源；**不含任何可执行文件**。
2. `manifest.json` 必须写全：`id / name / version / apiVersion / entry / description / author / license /
   iconGlyph / category / size / minSize / permissions`；`version` 是严格三段式 semver。
3. 脚本用 `(function () { ... })();` 包裹，只通过 `ScreenMate.register({ init(ctx) {...} })` 注册；
   **状态放注册对象实例上**（重挂 = 全新实例），`init` 建 DOM、`start` 起定时器、`dispose` 清理。
4. **颜色只来自两处**：CSS 用设计 token（`var(--text-primary)` 等）；品牌色 / 数据色写进 manifest 的
   `theme.providers`，JS 里用 `ctx.theme` 读。**插件 JS 与 CSS 里都不许出现颜色字面量**（门禁扫）。
5. 副屏卡片恒为**深色玻璃层**（[40](40-fluent-design-standard.md) §五）：插件只填卡片内容区，
   不画标题栏/外框；不得假设浅色底；高对比度、减少动效由 token 与 `ctx.appearance` 配合。
6. 响应式是硬要求：声明 `minSize`；宽度用 `@container`，高度/紧凑态用 `ctx.size` / `onSizeChanged`；
   关键信息不藏在 hover/click 后面（默认锁定时指针到不了副屏）。
7. 定时器只用托管版 `ctx.setInterval / clearInterval`（页面遮挡自动暂停）；网络只走
   `ctx.bridge.call("net.fetch", …)`；本地缓存放 `ctx.storage`（**禁止 `localStorage` 等共享存储**）。
8. 能力按最小权限声明：`permissions` 只能取 `time / system-stats / net / tray`，桥调用按权限逐条校验。
9. 密钥永不进插件设置/JS/日志/存储：manifest 声明 `secrets`（`hosts` + `urlPrefixes`），宿主代持，
   插件只通过 `net.fetchSecret` 让宿主带密钥发请求（当前仅内置插件开放）。
10. 仓库内插件必须过 `python tools/check-plugins.py`（随 `tools/check.ps1` 一起跑）。

---

## 一、插件形态与包结构

一个插件 = 一个目录（内置在 `web\plugins\<id>\`，用户插件在 `%APPDATA%\ScreenMate\user-plugins\<id>\`）：

```
<plugin-id>/
├── manifest.json     必须   声明（见第二节）
├── index.js          必须   入口脚本（也可由 entry 指定根内其它相对路径，默认约定 index.js）
├── style.css         可选   样式（经 style 指定；只作用于自己的 iframe 文档）
└── assets/…          可选   图片等本地资源（相对路径引用）
```

**包约束**（安装器 `PluginInstaller` 强制，门禁同样检查）：

| 约束 | 取值 |
|---|---|
| 容器格式 | `.ScreenMate`（zip 容器，`manifest.json` 在包根；兼容多包一层目录） |
| 文件数 / 解压体积 | ≤ 500 个文件 / ≤ 64 MB（防 zip 炸弹） |
| 路径 | 拒绝 `../` 越界（Zip Slip）、跳过重解析点（符号链接/联接） |
| 文件类型 | **禁止可执行/脚本/链接类**：`.exe .dll .com .scr .msi .sys .drv .cpl .bat .cmd .ps1 .psm1 .vbs .vbe .hta .lnk .reg` |
| id 保留 | 内置插件 id 是保留 id，用户插件不得同名覆盖（否则能顶掉内置插件的密钥声明） |
| 重复安装 | 同 id 已存在 → 拒绝（先卸载） |

运行环境（R8 隔离，2026-12-16）：仪表盘页（单 WebView2）内的 **Web 模块**，无原生代码；
**每个插件跑在自己的独立源 iframe 里**（`https://p-<label>-<hash>.screenmate.local/__sm/frame.html`），
DOM / 全局对象 / 存储与宿主页面和其它插件隔离；frame.html 由宿主生成（带自己的 CSP 响应头），
先加载宿主提供的 SDK（`/__sm/sdk.js`，提供 `ScreenMate.register` 与 `ctx`）、再加载插件入口与样式；
设计 token（`tokens.css`）由宿主加载进同一文档（CSS 自定义属性照常可用）。
桥调用的身份由宿主按消息来源（`e.Source` 的 host）判定，插件无法伪造。

## 二、manifest.json 规范

### 2.1 字段表

| 字段 | 必填（门禁） | 规则（宿主解析层强制） | 说明 |
|---|---|---|---|
| `id` | 是 | `^[a-z0-9][a-z0-9._-]{0,63}$`；目录名与 id 一致 | 唯一标识、目录名、保留 id 判定 |
| `name` | 是 | 1..48 字 | 卡片标题 / 设置列表名 |
| `version` | 是 | 严格 semver：`major.minor.patch[-pre][+build]` | 插件版本；宿主用它判断是否重挂 |
| `apiVersion` | 是 | 必须 `1` | 插件 API 主版本；不符拒载 |
| `entry` | 是 | 插件根内安全相对路径（禁绝对路径、`..`、反斜杠、协议） | 入口脚本 |
| `style` | 否 | 同上 | 样式表 |
| `description` | 是 | 4..120 字 | 设置列表 / 市场简介 |
| `author` | 是 | 1..64 字 | 作者或发布者（内置为 `ScreenMate`） |
| `license` | 是 | `[A-Za-z0-9.+-]{1,32}`（SPDX 风格） | 如 `MIT`、`Apache-2.0` |
| `iconGlyph` | 是 | 4 位十六进制码位；**必须登记** `tools/design/icon-glyphs.json` | Segoe Fluent Icons 单色图标（先渲染验证） |
| `icon` | 否 | 单个 emoji / 字符 | 仅当没有 `iconGlyph` 的老插件回退；宿主 chrome 不混排 emoji |
| `category` | 是 | `time / calendar / productivity / system / weather / finance / media / ambient / other` | 列表分组 / 市场分类 |
| `tags` | 否 | ≤ 8 个、每个 1..24 字 | 搜索标签（市场用） |
| `homepage` | 否 | https 绝对地址 | 主页 / 发布页 |
| `screenshot` | 否 | 插件根内安全相对路径；扩展名只允许 `.png / .jpg / .jpeg / .webp`；文件 ≤ 512KB | 市场截图（展示页 / 市场卡片用；缺省不显示；文件随包打包，市场索引给出 `screenshotUrl`） |
| `minAppVersion` | 否 | 严格 semver | 最低宿主版本；宿主更低时加载器跳过并记日志 |
| `size` | 是 | `{ "w": 1..4, "h": 1..4 }` | 网格模式占用格数（1 格 ≈ 卡片最小可读单元） |
| `minSize` | 是 | `{ "w": 1..2000, "h": 1..2000 }`（CSS 像素） | 自由布局缩放下限；**声明即为准**（2026-12-17，声明了就以声明值为限；不声明才用「内容自然高度」兜底——自适应内容靠它解锁更小档位） |
| `permissions` | 是 | 字符串数组，只能取能力白名单（见第三节）；无能力写 `[]` | 最小权限声明 |
| `settings` | 否 | 数组，见 2.2 | 宿主渲染设置表单并持久化 |
| `secrets` | 否 | 数组，见 2.3 | 密钥声明（宿主代持） |
| `theme` | 否 | `{ "providers": { "<id>": { "name", "accent", "accentTo"? } } }`，颜色 `#RRGGBB` | 品牌色 / 数据色的**唯一来源** |

### 2.2 `settings` 规范

- `key`：`^[A-Za-z][A-Za-z0-9_-]{0,31}$`，同插件内唯一；
- `type`：`boolean` / `string` / `number` / `select` / `places`；
- `label`：非空（用户看到的名称）；
- `default`：必填，且类型必须与 `type` 一致；`select` 的 `default` 必须在 `options` 里；
  宿主解析时会把缺省值归一化为类型默认值（boolean=false / number=0 / string="" / select=第一个选项 /
  places=空数组）；
- `places`（2026-12-18，地点列表）：值是**地点条目数组**（1..8 项）：
  - 「自动定位」条目：`{ "kind": "auto" }`（整个列表最多一项；**只有声明 `allowAuto: true` 的插件才允许**）；
  - 具体地点条目：`{ "kind": "place", "name": "成都", "region": "四川", "lat": 30.66667, "lon": 104.06667 }`
    （`name` 1..40 字、`region` 可选 ≤60 字、`lat` ∈ [-90, 90]、`lon` ∈ [-180, 180]）；
  - `allowAuto`（可选，boolean，默认 false；只用于 `places`）：允许「自动定位」条目；
  - 宿主渲染**地点列表编辑器**：条目列表（`自动定位` / 已选地点）逐条移除 + `添加地点`；
    至少保留 1 项、最多 8 项、同一地点自动去重；
  - `+ 添加地点` 是内联搜索（不是逗号分隔文本）：输入关键词（≥2 字、300ms 防抖）→ 宿主给候选
    （名称 + 省/市等区分信息）→ 点选后成为一个地点条目。
    候选检索由**宿主**提供（内置地理编码，端点由宿主固定、不接受 manifest 传 URL；
    与 `net.fetch` 走同一 NetProxy 网络边界；全局网络代理关闭时禁用搜索并提示）；
  - 兼容：旧版把同一设置存成逗号分隔字符串（如 `"成都，上海"`）时，宿主设置页与插件都按
    「只有名称、没有坐标的条目」读取（自动定位别名 `自动定位/自动/当前位置/auto`），保存后写回数组格式；
  - 使用 `places` 的第三方插件请声明 `minAppVersion`（旧宿主解析到不认识的设置类型会拒载整个插件）。
- `options`：`select` 必须有非空、不重复的字符串数组；
- `description`（可选，2026-12-18）：1..200 字的一句话说明，显示在设置行标题下方。
  写「这个设置是干什么的 / 怎么填」，不写实现原理（同 [40](40-fluent-design-standard.md) §七文案规范）；
- `optionLabels`（可选，只用于 `select`）：`{ "<option>": "<显示名>" }`，把存储值映射成用户看得懂的名称
  （如 `C → 摄氏度（°C）`）；键必须是 `options` 里的值，显示名 1..40 字。缺省或漏项时按存储值原样显示。
  存储与 `ctx.settings` 里**仍然是原始 option 值**（显示名只用于设置界面）。

设置项只放**用户需要改的配置**；缓存 / 状态走 `ctx.storage`，不要塞进设置。

### 2.3 `secrets` 规范（密钥）

| 字段 | 要求 |
|---|---|
| `key` | `^[A-Za-z][A-Za-z0-9_-]{0,31}$`，同插件内唯一 |
| `label` | 设置窗口里显示的名字（简短名称，如「MiniMax 订阅 Key」；下拉框与横条标题都用它） |
| `description` | 可选：设置行说明（1..200 字）——这个 Key 是什么 / 去哪拿；缺省不显示 |
| `hosts` | **必填**：允许带此密钥请求的域名白名单（精确匹配、非空、合法域名） |
| `urlPrefixes` | 规范要求声明（门禁强制；旧插件缺省时宿主回退域名级判定）：https 前缀，且必须落在 `hosts` 内 |
| `consoleUrl` / `consoleUrls` | 可选：去哪里拿密钥，必须 https |
| `probeUrl` | 可选：「测试连接」探测地址，必须 https |
| `authHeader` | 可选：注入密钥用的请求头名（默认 `Authorization`；只允许字母 / 数字 / 连字符，≤64 字符） |
| `authPrefix` | 可选：密钥值前缀（默认 `Bearer `；可为空串，如智谱用量接口直接使用 `Authorization: <key>`）；禁止换行 |

> `authHeader` / `authPrefix` 是给「鉴权头不是 Bearer」的官方接口用的（2026-12-19 新增，兼容旧 manifest：缺省 = `Authorization: Bearer `）。
> 它只决定**同一个白名单密钥**怎么放到请求头里，不放宽 `hosts` / `urlPrefixes` / 频率上限；
> 设置窗口「测试连接」、宿主托盘取数与插件 `net.fetchSecret` 三处使用同一份声明。
>
> 设置页的密钥区（2026-12-19 重做，docs/design/40 §七「密钥列表」）：
> **只列已配置或本次从下拉框添加的密钥**（单密钥插件始终显示，不出下拉框）；
> 每条是一根横条（名称 + 状态 + Key 输入 + 说明 + 控制台链接 + 测试连接 + 清除 / 移除）。
> 所以 `label` 要短、`description` 写说明 —— 别把两句塞进 `label`。

宿主用 DPAPI(CurrentUser) 加密存 `%APPDATA%\ScreenMate\secrets\<pluginId>.json`；
`net.fetchSecret` 强制 https + `hosts`/`urlPrefixes` 白名单 + 频率上限（30 次 / 10 分钟）；
**明文永不下发**，插件只拿得到 `secrets.list` 的元信息（配置与否 / 更新时间）。

### 2.4 主题（`theme.providers`）

- 颜色**只能**在这里声明（`#RRGGBB`；`accentTo` 可选，表示渐变终点）；
- 用途：品牌标识（如 MiniMax / MiMo）、数据/设备标识（如 NVIDIA / AMD / Intel）、插件自有材质调色板（如时钟 / 月历）；
- 插件通过 `ctx.theme` 读（宿主把 manifest 原样透传给页面）；
- **不允许**在插件 JS / CSS 里写颜色字面量（门禁扫；CSS 用设计 token，JS 用 tokens 或 `ctx.theme`）。

## 三、能力模型（`permissions` 与桥方法）

宿主按「**方法 → 所需权限**」逐条校验（`BridgeDispatcher`）；未声明的权限调用直接返回错误
`插件缺少权限：xxx`。能力白名单之外的值会在解析 manifest 时直接拒载。

| 权限 | 桥方法 | 说明 |
|---|---|---|
| `time` | `time.now()` | 服务器/本机时间（通常直接用 `Date`） |
| `system-stats` | `system.info()`、`system.stats()` | 主机名 / 显示器列表；系统快照（CPU/内存/温度/风扇/GPU，后台采样，返回上一轮） |
| `net` | `net.fetch(url, opts)` | 受控网络代理：仅 http/https、禁内网（含 DNS 解析后）、手动跟随重定向 ≤3 跳、超时 ≤30s、响应 ≤2MB；用户可在设置里全局关闭 |
| `net` | `secrets.list()`、`net.fetchSecret(opts)` | 密钥元信息 / 宿主带密钥发请求（当前**仅内置插件**可用，受 2.3 全部约束） |
| `tray` | `tray.publish({sections})`、`tray.clear()` | 往系统托盘提示发布结构化内容（纯文本；宿主校验上限：分区 ≤8、条目 ≤20、文本 ≤64 字、颜色 `#RRGGBB`、百分比 0..100） |
| 无 | `settings.get()` / `settings.set(patch)` | 读写**本插件**设置（按 `pluginId` 分文件；写入后推送 `settingsChanged`） |
| 无 | `storage.get/set/remove` | 插件私有键值存储（`ctx.storage` 封装；按插件分文件，卸载一起删） |
| 无 | `ui.setSize(w, h)` | 运行时申请调整网格占用（宿主当前返回 true） |
| 无 | `log(message)` | 写宿主日志（前缀 `[plugin:<id>]`） |

**最小权限原则**：不用网络就不要声明 `net`；不读系统指标就不要声明 `system-stats`。
市场审核会核对「声明的权限 ⊇ 实际调用的方法」。

**插件身份边界（R8，2026-12-16 已落地）**：每插件独立源 iframe，宿主从消息来源 host 反查真实 `pluginId`
（插件 payload 里的 `pluginId` 一律被覆盖）；插件不能调布局类桥方法；宿主页面（`screenmate.local`）
的桥调用只允许白名单（布局类 + 编辑模式的插件增删 + `log`）。后果：插件之间读不到彼此 DOM / 存储 / 全局对象，也不能冒用别人的身份。
密钥侧边界不变：`net.fetchSecret` 仅内置插件 + `hosts`/`urlPrefixes` 白名单 + 频率上限。
实现见 [docs/research/11](../research/11-plugin-market.md) §6.2 与 `App/Hosting/PluginFrameHost.cs`
+ `Plugins/PluginHostNames.cs` + `frontend/js/plugin-frame-sdk.js`。

**宿主页面专属桥方法（2026-12-17）**：`plugins.listAvailable`（列出已安装但未启用的插件）与
`plugins.setEnabled({ pluginId, enabled })`（启用 / 禁用插件）**只给宿主页面用**——它们同时登记在
`BridgeCaller.HostPageMethods`（页面可调）与 `BridgeCaller.HostOnlyMethods`（插件一律拒绝），
供副屏编辑模式「添加插件 / 卡片叉号」使用（docs/design/23 §4.8）。插件永远调不到这两个方法。

## 四、运行时契约（`ctx` 与生命周期）

### 4.1 注册与生命周期

```js
(function () {
  ScreenMate.register({
    init(ctx) {},                    // 必须：构建 DOM 到 ctx.root（只建结构，不建定时器）
    start() {},                      // 可选：挂载后启动定时器 / 首次刷新
    onSettingsChanged(settings) {},  // 设置变更（宿主推 settingsChanged 或 settings.set）
    onSizeChanged({ w, h }) {},      // 卡片像素尺寸变化
    onInputModeChanged(mode) {},     // 'locked' | 'unlocked'（过界手势）
    onVisibilityChanged(visible) {}, // 页面被遮挡 / 恢复
    onAppearanceChanged(a) {},       // 外观快照变化（见 4.2 ctx.appearance）
    dispose() {},                    // 清理定时器 / 监听 / 光源
  });
})();
```

- 脚本在插件自己的 iframe 文档里加载（独立源）；SDK 的 facade 只暴露 `ScreenMate.register`；
  规范仍要求 IIFE 包裹（避免顶层 `let/const` 与同页面其它脚本冲突）。
- **状态必须是实例级的**：所有可变状态挂在注册对象（`this.xxx`）上或 `init` 里创建，
  不要放文件顶层闭包变量——设置变更导致重挂、或卸载再挂载时，顶层状态会让新实例拿到旧数据
  （踩过的坑：日历重挂后沿用「上次渲染日」→ 卡片空白）。
- **初始状态补发**：`start()` 之后宿主立刻把当前状态补发一遍
  （`onSizeChanged` / `onAppearanceChanged` / `onInputModeChanged` / `onVisibilityChanged`），
  插件必须容忍这些回调在任意时刻被调用（带状态快照，不用假设「先来事件后有值」）。
- 单个插件的回调抛错会被宿主捕获并只影响这一张卡；`init`/脚本加载失败显示宿主错误态。
- **不要**在 `start()` 之外用裸 `setTimeout` 挂长驻任务；一次性 `setTimeout` 可以，但必须在 `dispose` 里清掉。

### 4.2 `ctx` 字段

| 字段 | 说明 |
|---|---|
| `ctx.root` | 卡片内容容器（插件 iframe 文档内、`.sm-scope` 容器里）。宿主负责卡片外壳（图标 + 标题）与网格定位，插件不要自己画标题栏/外框 |
| `ctx.settings` | 当前设置快照（宿主已按 manifest 默认值合并用户值） |
| `ctx.size` | 当前卡片像素尺寸 `{ w, h }`（实时更新；变化时回调 `onSizeChanged`） |
| `ctx.plugin` | `{ id, name, version }` 只读身份信息 |
| `ctx.theme` | manifest 的 `theme.providers`（没声明为 `null`） |
| `ctx.appearance` | 运行时外观快照：`{ performanceTier: 'performance'\|'balanced'\|'saver', reducedMotion, highContrast, colorScheme }`（`colorScheme` 当前恒为 `'dark'`，见第五节） |
| `ctx.bridge` | 已按插件 id 作用域化的桥：`ctx.bridge.call(method, params)`（自动带 `pluginId`；SDK 会把同一微任务里的多次调用合并成一批） |
| `ctx.storage` | 私有存储：`get(key)` / `set(key, value)` / `remove(key)`（均返回 Promise；值必须可 JSON 序列化） |
| `ctx.setInterval(fn, ms)` / `ctx.clearInterval(handle)` | **托管定时器**：全页一个调度器；页面遮挡自动暂停、恢复不补跑；间隔下限 100ms；**回调以注册对象（`ScreenMate.register` 的对象）为 `this` 调用**（回调里可以直接写 `this.ctx` / `this.el`；建议再 `.bind(this)` 双保险） |
| `ctx.light.set({ color, intensity, radius, falloff })` / `ctx.light.clear()` | 自己的氛围光源（全页最多 4 个；省电档关闭） |

### 4.3 `ctx.storage` 边界（宿主强制）

| 项 | 限制 |
|---|---|
| key | `^[A-Za-z0-9][A-Za-z0-9_.-]{0,63}$` |
| 单值 | 序列化后 ≤ 16 KB |
| 单插件总量 | 序列化后 ≤ 128 KB |
| 隔离 | 按 `pluginId` 分文件（`plugin-storage\<id>.json`）；卸载插件时删除 |
| 用途 | 缓存与轻量状态（如天气上次结果、用量上次快照）；**禁止存密钥 / 敏感凭据** |

> 为什么禁 `localStorage`：所有插件共用同一个页面源，`localStorage` 是全插件共享的——
> 既是命名冲突源也是数据泄露面，卸载后还会残留。

## 五、视觉、主题与深浅色

- **卡片外壳由宿主渲染**（`.plugin` 玻璃外壳 + `.plugin-head` 图标/标题 + 错误/加载态）；
  插件只渲染 `ctx.root` 里的内容。
- **副屏恒定深色玻璃层**（[40](40-fluent-design-standard.md) §五）：不跟随系统深浅色。
  因此插件内容按「深色底、可压在任意壁纸上」来设计：
  - 文字/线条/表面一律用 `tokens.css` 的语义 token（`--text-primary`、`--text-secondary`、
    `--surface-tertiary`、`--stroke-divider`、`--glass-*`、`--data-*` 等）——token 变了自动跟随；
  - **不得写死颜色**（门禁：CSS 颜色字面量由 `check-design.py` 拦；JS 颜色字面量由 `check-plugins.py` 拦）；
  - **插件 CSS 里 `var(--x)` 只能引用 `tokens.css` 已有 token**（`check-design.py` 会查「不存在的 CSS 变量」）——
    插件专属的动态色（如天气场景调色板）放 `theme.providers`、由 JS 读 `ctx.theme` 写**内联样式**
    （透明度变体 = hex + 两位 alpha 后缀；参考 `plugins/weather`，见 [43](43-weather-plugin.md)）；
  - 不得假设浅色背景（不要用黑色文字、白色纯底块）。
- **设置页**由宿主 WPF 渲染，自动跟随系统深浅色与强调色——插件不负责绘制设置界面，
  只通过 `settings` schema 描述字段。
- **高对比度**：宿主跟随系统 `forced-colors`；插件用 token 即可，必要时按
  `ctx.appearance.highContrast` 降级装饰性元素（如彩色渐变改为纯文字）。
- **减少动效**：系统开启「减少动态效果」时 `ctx.appearance.reducedMotion = true`，
  且**含 `transition` / `animation` 的插件 CSS 必须写
  `@media (prefers-reduced-motion: reduce) { … }` 关掉动效**（门禁强查）。
- **性能相关外观**：`ctx.appearance.performanceTier` 为 `saver` 时不要播放非必要动画 / 高频刷新；
  动画预算由宿主统一管理（超出预算的卡片动画会被宿主暂停），插件正常写 CSS 动画即可。
- **排版**：字号 / 行高用字阶 token（12/14/18/20/28/40/68）；读数用 `font-variant-numeric: tabular-nums`；
  不用自定义字体、不引入外部资源（CSP 拦远程脚本/样式/直连）。
- **图标**：卡片头图标由宿主用 manifest 的 `iconGlyph` 渲染；插件内容区可用 emoji 表达状态（如天气），
  但不要用它冒充宿主 chrome 图标。
- **内容安全**：设置 / 网络 / 存储里的文本是不可信输入 → 拼 HTML 前必须转义（`escapeHtml`）或 `textContent`。

## 六、动态响应与弹性布局

插件要同时在三种布局与多种屏幕条件下可用：**网格模式**（按 `size.w/h` 占格，列数固定或自动
`autoColumns` 上限 16、最小可读单元 96×64）、**自由布局**（位置/尺寸按比例，缩放不得小于 `minSize`）、
**布局编辑模式**（拖拽/缩放，宿主挂起光标裁剪）。

1. **必须声明 `minSize`**：自由布局缩放下限（CSS 像素）；同时向宿主说明「多小还能看」。
2. **宽度自适应用容器查询**：`.sm-scope` 是 `container-type: inline-size`，用
   `@container (max-width: …em)` 降字阶、收次要信息（参考 `clock` / `weather` / `sysmon`）。
3. **高度 / 紧凑态用 `ctx.size` / `onSizeChanged`**（参考 `sysmon`），或用宽高综合判断切换 `.compact` 样式。
4. **紧凑时先丢次要信息**：说明文字、来源标签、时间戳、图例 → 保住主读数（数字/进度条/状态）。
5. **不要依赖固定像素**：不写死卡片宽高，不出现横向滚动条；文本溢出用 `ellipsis` 或换行；
   `min-width: 0` 处理 flex/grid 子项压缩。
6. **锁定态设计**：默认光标被锁在主屏，插件 DOM 收不到指针事件——**不得把关键信息藏在 hover / click 后面**。
   需要交互的控件（如勾选）只在解锁时才有意义，且必须有可访问名称。
7. **无障碍**：动态读数的容器给 `aria-label`（或 `role`）；装饰元素 `aria-hidden="true"`；
   不要把「唯一的信息」做成纯颜色编码（颜色 + 文字/图标至少两重表达）。
8. **性能预算**：
   - 禁止 `backdrop-filter`、`mix-blend-mode`、滤镜模糊（会触发回读/打满 GPU）；
   - 禁止在卡片内自建 `requestAnimationFrame` 死循环；动画交给 CSS，由宿主预算管理；
   - 每卡 DOM 节点控制在 ~200 个以内；定时刷新优先 ≥ 1 秒、能慢则慢（用 `ctx.setInterval`，间隔按设置）；
   - 隐藏在遮挡期间不自转（托管定时器自动暂停；异步轮询循环必须检查 `onVisibilityChanged` / 用托管定时器）；
   - 桥调用尽量批量（SDK 已自动微任务批量；同批相同调用宿主去重）；缓存结果避免重复请求。

## 七、安全性限制（宿主强制 + 门禁）

| 边界 | 规则 |
|---|---|
| 脚本 | IIFE 包裹；每个插件在自己的独立源 iframe 里执行（`p-<label>-<hash>.screenmate.local`）；iframe 文档 CSP：`default-src 'none'; script-src 'self'; connect-src 'none'`（真实响应头，禁止内联脚本 / 直连网络）；iframe 导航只许停在自己的 `/__sm/frame.html`；顶层导航只许停在宿主虚拟主机，`NewWindowRequested` 一律拦 |
| 禁用的 Web API（门禁扫） | 裸 `setInterval`、裸 `fetch`、`XMLHttpRequest`、`WebSocket`、`sendBeacon`、`window.open`、`document.write`、`eval`、`new Function`、动态 `import()`、`localStorage`、`sessionStorage`、`document.cookie` |
| 网络 | 只能 `net.fetch`（宿主 `NetProxy`：禁内网/回环/链路本地、逐跳校验重定向、超时/体积上限）；不能直连互联网；`img`/`css` 不得引用外部 URL |
| 密钥 | 宿主代持 + DPAPI；插件拿不到明文；`net.fetchSecret` 需声明 `secrets`（hosts + urlPrefixes）、仅内置插件、有频率上限；密钥不得进 settings / storage / 日志 |
| 文件 / 系统 | 无文件系统 / 注册表 / 进程 / 原生代码能力；插件包禁止可执行文件类型；不得引用插件目录外的本地文件 |
| 安装 | Zip Slip / Zip 炸弹 / 保留 id / 重复安装 / 路径越界全部拒装；入口与样式必须在插件根内 |
| 存储 | 按插件分文件隔离、key 字符集与容量上限（4.3）、卸载删除；只放 JSON 值 |
| 隐私 | 只声明用得到的能力；不上传用户数据；日志里不打印用户配置/密钥；`net.fetchSecret` 不用于与插件功能无关的请求 |

> 前端 SDK 的 `ScreenMate.bridge.call` 是页面全局对象，插件**必须**用 `ctx.bridge`（已带 `pluginId`），
> 不要绕过 `ctx` 直接调全局桥（权限/设置/存储都靠 `pluginId` 归属；绕过会拿不到身份或归属到别人）。

## 八、版本与兼容

- **`apiVersion`**：主版本。宿主只接受 `1`；同主版本内 API **只增不改不删**（新增字段/方法/回调可选）。
  不兼容变更必须升主版本并给迁移窗口。
- **`version`**：插件自身版本，严格 semver。宿主用它判断是否需要重挂（版本变 = 卸载重建）。
- **`minAppVersion`**：插件要求的最低宿主版本。宿主版本更低时加载器跳过并写日志；
  不静默降级。
- **新增可选字段向后兼容**：老 manifest 缺 optional 字段照常加载（解析层宽松），
  但**仓库内置插件与模板必须满足本文全部门禁**（门禁严格）。
- **弃用流程**：先文档标注 deprecated + 记日志提示（至少一个小版本），再移除；
  移除前需要在 [CHANGELOG](../../CHANGELOG.md) 与本文写明迁移方式。

## 九、工程化与门禁

| 环节 | 位置 | 做什么 |
|---|---|---|
| 宿主解析校验 | `Plugins/PluginManifest.cs` + `PluginStandard.cs` | id/版本/路径/尺寸/权限/设置 schema/密钥/主题/元信息格式；不合法直接拒载（`PluginManifestException`） |
| 安装校验 | `Plugins/PluginInstaller.cs` | 包结构、Zip 安全、保留 id、重复安装、**禁止可执行文件** |
| 加载与兼容 | `Plugins/PluginLoader.cs` | `minAppVersion` 检查、设置合并、元信息注入 `PluginDescriptor` → `plugins.json` |
| 运行时桥 | `App/Hosting/PluginBridge.cs` + `Core/Bridge/BridgeDispatcher.cs` | 权限逐条校验、`ctx.storage` 桥、`net.fetch`/`fetchSecret` 边界、托盘与布局桥 |
| 前端运行时 | `src/frontend/js/plugin-host.js` + `plugin-frame-sdk.js` + `dashboard.js` | 宿主页面只建卡片 + iframe + 中继状态（尺寸/设置/输入模式/可见性/外观/动画预算）；iframe 内 SDK 提供 `ctx`（托管定时器、`ctx.storage` / `ctx.appearance` / `ctx.plugin` / `ctx.light`）并上报自然内容高度与动画状态；增量挂载 / 卸载 / 更新 |
| 隔离宿主 | `App/Hosting/PluginFrameHost.cs` + `Plugins/PluginHostNames.cs` | 每插件独立主机名、`WebResourceRequested` 供文件 + 生成 frame.html（CSP 头）、iframe 导航守卫、按 `e.Source` host 反推 pluginId、桥身份注入（`Core/Bridge/BridgeDispatcher.cs` 的 `BridgeCaller`） |
| 设计门禁 | `tools/check-design.py` | 插件 CSS 与模板：颜色字面量、尺寸 ramp；manifest 的 `iconGlyph` 是否已登记 |
| 插件门禁 | `tools/check-plugins.py` | manifest 必填元信息与 schema、权限白名单、密钥白名单、主题色、**IIFE / 禁用 API / JS 颜色字面量 / reduced-motion / 禁外部资源 / 禁止可执行文件**；可选 `screenshot` 存在性 / 类型 / 尺寸（≤512KB） |
| 打包前自查 | `tools/package-plugin.ps1` | 打包前自动跑 `check-plugins.py --path <插件目录>`（manifest 基础校验 + 规范门禁），不过不打包 |
| 验证入口 | `tools/check.ps1` | 编译 → 单测 → 格式 → 前端单测 → JS 语法 → 架构预算 → 主题产物 → 设计门禁 → **插件规范门禁** → 链接 |
| 运行时冒烟 | `ScreenMate.App.exe --plugins-probe` | 不接管、不进托盘，验证全部内置插件在 iframe 隔离链路下注册并渲染（文本由宿主 `CollectFrameReportAsync` 代读）；`--isolation-probe` 验证隔离本身 |

新增规范条款时：**先改本文 → 改解析/门禁 → 改内置插件与模板 → 跑 `tools\check.ps1`**。

## 十、插件市场准备（当前做到哪、还差什么）

> 市场方案与已拍板决策见 [docs/research/11](../research/11-plugin-market.md)（2026-12-16）：
> **GitHub 当后端**（集中索引仓库 + Actions 门禁 + 静态 `index.json`）、集中 PR 提交、
> 首次准入人工扫描 + 后续版本自动发布、手动检查 + 打开插件页静默检查、**先做 R8 隔离再开市场**。
> **P0（R8 隔离）已于 2026-12-16 落地**（见 §三 身份边界与 §九 表）；
> **P1 市场 MVP 已随 v1.20.0 发布（2026-12-16）**：索引解析/过滤/客户端缓存/升级替换与回滚/
> 来源记录/设置 → 插件页市场区/下架名单禁用（`ScreenMate.Plugins` 的 `PluginMarket*` + `InstalledPluginStore`）；
> 索引仓库 `ScreenMate-Plugins` 已上线（`publish.yml` 门禁 + 打包 + 滚动 Release + `index.json`）；
> **P2 体验（2026-12-16 已随 v1.21.0 发布）**：可选 `screenshot` 字段（见 §二 字段表）、索引 `history` 与客户端
> 历史版本 / 重装入口、展示页（Pages）、作者 CI 模板。剩余 2/3/5 项（签名 / 审核清单 / API 兼容承诺）仍在开放后评估。

**已就绪（本次规范 + 工程化）**：
插件身份与版本（严格 semver、id 字符集）、元信息（author / license / homepage / category / tags /
description / iconGlyph）、宿主版本要求（`minAppVersion`）、能力白名单与最小权限、
密钥边界（hosts + urlPrefixes + 频率上限）、私有存储隔离（`ctx.storage`）、统一门禁脚本、
模板与 5 个内置插件全部按新规范迁移。

**开放第三方插件市场前仍然必须做（未做，别跳过）**：
1. ~~**R8 插件隔离**~~ **已完成（2026-12-16）**：每插件独立源 iframe，宿主按消息来源反推真实 `pluginId`
   （见第三节与 [docs/research/11](../research/11-plugin-market.md) §6.2）；
2. **发布者身份与签名**：插件包签名 / 发布者校验（当前安装包未签名，v1 信任模型 = 本地即信任）；
3. **审核清单**：权限声明与实际调用一致、无外部资源、隐私说明、内容合规；
4. ~~**分发与更新通道**~~ **已实装（2026-12-16，待发版）**：市场索引（`index.json` + `blocklist.json`）、
   在线安装 / 更新（sha256 + 升级替换 + 失败回滚）、来源记录与下架禁用；客户端宿主侧也会做与门禁等价的强校验。
   `apiVersion` 1 之外的市场条目被过滤；内置保留 id 不从市场展示 / 更新。
5. **API 兼容承诺**：公开的 `apiVersion` 变更流程与支持窗口（本文第八节是起点）。

在这些完成之前，插件市场**不开放**；本文的规范与门禁先保证「自研 + 模板 + 未来迁移」不走偏。

## 十一、内置插件与模板的合规现状（2026-12-16）

| 插件 | id | 版本 | 分类 | 权限 | 说明 |
|---|---|---|---|---|---|
| 时钟 | `clock` | 2.1.0 | time | `time` | 机械翻页（默认）+ 极简大字两种样式（`style` 设置）；4 位翻页页片 + 秒窗 + 日期；12/24 小时制；调色板来自 `theme.providers`；容器查询降档 + `onSizeChanged` 紧凑态；reduced-motion 关翻页；见 [46](46-clock-calendar-enhancements.md) |
| 月历 | `calendar` | 2.1.0 | calendar | — | 桌面纸质月历（今日大号日期 + 按当月周数的整月网格）；今日圆形强调标记 + `aria-current="date"`；周起始日设置；独立开关节日 / 公休日标注（`showHolidays`，离线数据 + 窄卡单字休 / 班）与农历（`showLunar`，内嵌 1901–2100 年表，不用 Intl）；调色板来自 `theme.providers`；见 [46](46-clock-calendar-enhancements.md) |
| 系统监控 | `sysmon` | 1.2.0 | system | `system-stats` | 实例级定时器/GPU 节点；厂商标识色来自 `theme.providers`；`onSizeChanged` 紧凑态 |
| 天气 | `weather` | 3.0.0 | weather | `net` | 完整天气面板（实况/逐时/7 天/空气/天文）+ 整卡连续天气场景（内联 SVG 形状 + CSS 动画，颜色来自 17 项 `theme.providers` 调色板）；IP 自动定位 + 多地点（区县级地理编码）；设计记录见 [43](43-weather-plugin.md) |
| Token 用量 | `token-usage` | 1.3.0 | finance | `net` | 缓存迁到 `ctx.storage`；品牌色来自 `theme.providers`（去掉 JS 颜色常量）；实例级状态 |
| 模板 | `my-plugin` | 0.1.0 | other | — | 完整规范示例（元信息 / 生命周期 / 容器查询 / 转义 / README 清单） |

已退役的内置插件：`countdown`（倒数日）、`lamp`（台灯）——插件目录已删除；两个 id 仍属保留 id
（旧布局 / 场景里可能还有引用，不允许新插件顶替同名 id）。`ctx.light` 平台能力保留，不随台灯示例退役。
