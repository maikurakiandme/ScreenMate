# 11 插件市场：GitHub 当后端（集中索引 + 自动门禁）

> ⚠️ **已退役（2026-12-19）：插件市场功能整体删除，不再支持** —— 客户端市场页 / 索引仓库 / 探针 /
> 构建脚本与来源记录均已移除；本文仅作决策历史与实测记录保留，**不要照着实现**。
> **仍然有效的部分**：§六（6.1 / 6.2）的 R8 插件隔离（每插件独立源 iframe + 按消息来源反推 `pluginId`），
> 现行描述见 [docs/design/42](../design/42-plugin-standard.md) §三。
>

> 状态：**现行 · 方案已拍板；P0 = R8 隔离随 v1.19.1 发布；P1 市场 MVP 随 v1.20.0 发布；
> P2 体验（历史版本回滚 / 截图 / Pages 展示页 / 作者 CI 模板）已随 v1.21.0 发布（2026-12-16）**。
> 结论先行：**不搭服务器、不做后台**——一个公开的索引仓库 + 一条 GitHub Actions 流水线 + 一份静态
> `index.json` 就是全部后端；你只维护「准入规则 + 一个 CI 脚本」。客户端只拉 `index.json`
> 与包直链（**不碰 GitHub API**，避开 60 次/时/IP 的限流），在设置 → 插件页里完成浏览 / 安装 / 更新。
> 相关：插件规范唯一权威 [42](../design/42-plugin-standard.md)、
> 隔离前置 [research/00](../research/00-research-backlog.md) R8、分发通道复用 [11](../design/11-auto-update.md) 的思路。

## 用户拍板（2026-12-16）

| 决策 | 选择 |
|---|---|
| 提交与分发模型 | **集中仓库 PR**：作者把插件目录 PR 进 `ScreenMate-Plugins`，合并即由 CI 打包发布 |
| 审核深度 | **门禁 + 合并时扫一眼**：CI 必须全绿；首次准入人工看几分钟（权限 / 网络地址 / 代码）；后续版本自动发布不再审，出问题走撤下 |
| 客户端更新触发 | **手动检查 + 打开插件页时静默检查**：有更新显角标，用户点「更新」才装；无后台定时请求 |
| 安全前置 | **先做 R8 隔离，再开市场** |

## 一、为什么 GitHub 够用、以及红线在哪

| GitHub 面 | 用途 | 维护成本 |
|---|---|---|
| 仓库 PR + 目录 | 作者提交插件的入口；代码即产物 | 只有「首次准入」需要你点击合并 |
| Actions | 跑现成的 `tools/check-plugins.py` → 打包 `.ScreenMate` → 上传资产 → 重写 `index.json` | 一次写好，之后自动 |
| 滚动 Release | 存包（assets **只增不删**，旧版本可回滚） | 无 |
| Pages（可选，P2） | 用 `index.json` 渲染一个能看 / 能搜的网页版目录 | 无 |

两条红线：

1. **客户端只读静态文件 + 直链**：`index.json` 走 raw / Pages，包走 `github.com/.../releases/download/...` 的直链
   → 不消耗 GitHub API 配额（未认证 60 次/时/IP 的限制已在自动更新链路上踩过，见 11）。
2. **准入审的是「产物」不是「链接」**：索引绝不指向作者仓库的最新 release——作者能覆盖同名资产、删库、
   改代码绕过审查。复刻进索引仓库 Release 的包才是被审过的那一份，sha256 跟着索引走。

## 二、索引仓库与 CI

```
ScreenMate-Plugins/                  公开仓库（你维护）
├── plugins/<id>/…                  作者 PR 提交的插件目录（manifest.json / index.js / style.css / assets）
├── blocklist.json                  下架 / 拉黑（手动维护）
├── README.md / CONTRIBUTING.md     提交步骤、规则（id 所有权、许可、下架流程）
└── .github/workflows/publish.yml
      on push to main:
        1. 逐插件跑 check-plugins.py（与仓库内同一份脚本，由 ScreenMate 仓库同步/引用）
        2. 打包 <id>_plugin-<version>.ScreenMate
        3. 上传到滚动 Release（tag 如 plugins-latest；同名资产已存在则跳过，保留历史版本）
        4. 生成 index.json（含 sha256 / size / 发布信息）发布到 Pages 分支
```

- **版本更新不需要 PR**：作者改完自己仓库 / fork 的 `plugins/<id>/` 提 PR → 合并后 CI 自动发新版本、改索引；
  若采用「作者在自己仓库改了再同步」的流程，同样只是再合并一次。你的动作只有「看门禁是否绿 + 合并」。
- 门禁脚本**单一来源**：`check-plugins.py` 留在 ScreenMate 仓库，索引仓库的 workflow 拉取固定版本来跑；
  改规则只改一处（42 第九节）。

## 三、`index.json` 契约

```json
{
  "schemaVersion": 1,
  "generatedAt": "2026-12-16T10:00:00Z",
  "plugins": [
    {
      "id": "clock", "name": "时钟", "version": "1.2.0",
      "apiVersion": 1, "minAppVersion": "1.18.0",
      "description": "……", "author": "……", "license": "MIT",
      "category": "time", "tags": ["clock"],
      "iconGlyph": "E121", "permissions": ["time"], "size": { "w": 1, "h": 1 },
      "url": "https://github.com/<org>/ScreenMate-Plugins/releases/download/plugins-latest/clock_plugin-1.2.0.ScreenMate",
      "sha256": "…", "sizeBytes": 12345, "publishedAt": "2026-12-16T10:00:00Z",
      "screenshotUrl": "https://raw.githubusercontent.com/<org>/ScreenMate-Plugins/main/plugins/clock/shot.png",
      "history": [
        { "version": "1.1.0", "url": "https://github.com/…/clock_plugin-1.1.0.ScreenMate",
          "sha256": "…", "sizeBytes": 12000, "publishedAt": "2026-12-01T10:00:00Z" }
      ]
    }
  ]
}
```

- 可选字段（P2，向后兼容，旧客户端忽略）：
  - `screenshotUrl`：manifest `screenshot`（可选，插件根内相对路径，png/jpg/jpeg/webp，≤512KB）指向的
    仓库原文件直链（raw）；
  - `history`：历史版本列表（旧版本；同字段结构 `version / url / sha256 / sizeBytes / publishedAt / minAppVersion?`）。
    由 `build-market-index.py` 读旧 `index.json` 自动合并（并入旧当前条目与旧 history；去掉当前版本；
    按 semver 降序；最多 20 个）。客户端用它做「版本…」回滚 / 重装。

- 客户端过滤：`apiVersion` 必须为 1；`minAppVersion` 高于当前应用版本 → 显示「需要更新 ScreenMate」；
  `blocklist.json` 命中的 `id` / `id@version` → 隐藏并**禁用已安装的该版本**。
- 索引基地址可配置（设置 / 类似 `--update-source` 的命令行），出问题或需要镜像时可整体替换。
- 索引文件由客户端缓存到 `%APPDATA%\ScreenMate\plugin-market\index.json`（带 ETag / 上次时间），
  断网时仍显示上次列表，**不发任何后台请求**（打开插件页 / 点「检查更新」才拉）。

## 四、客户端：市场页在哪、装和更怎么走

- **入口**：设置 → 插件页。一个页面两段——「已安装」（含来源徽标：内置 / 市场 / 本地；有更新时显示「更新」按钮；
  市场认识的插件有「版本…」按钮 → `PluginVersionPickerWindow` 列出当前版本 + `history`，可回滚或重装；
  同版本重装允许，下架版本 / `minAppVersion` 不满足的拒绝）
  + 「插件市场」（可浏览、搜索、按分类筛、安装；有 `screenshotUrl` 的条目在索引里带截图，展示页显示）。
  `Checking` 时机：打开插件页静默拉一次 + 显式「检查更新」按钮。
- **安装 / 更新的宿主链路**（App 层只接线，纯逻辑在 `ScreenMate.Plugins` / `Core`）：
  1. 下载包到临时目录（https、域名从索引里的 `url` 取、超时 + 体积上限 64MB、sha256 校验）；
  2. `PluginInstaller` 新增**升级路径**：解压到 staging → 严格校验（与门禁一致）→ 老目录改名备份 → 换新 →
     失败回滚 → 成功删备份；
  3. 通知前端增量 `NotifyPluginsChanged`（不整页 `Navigate`/`Reload`，见 42 规模化约束）；
  4. `plugins.json` 记录来源与索引版本，供「已安装」列表显示更新。
- **严格校验**：市场来的包在宿主侧也必须过与门禁等价的全套校验（不能只靠 CI 拦），
  且「第三方插件」的身份判定与安装渠道无关（所有非内置 id 一律按第三方约束）。
- **UI 细节**：权限声明用人话展示（「要联网」「要读系统信息」），安装前可见；包大小 / 版本 / 作者 / 协议。

## 五、更新语义（必须写死的边界）

| 项 | 规则 |
|---|---|
| 版本比较 | 严格 semver；忽略 `-pre` 预发布；同版本不重复更新 |
| 设置 | 同 `pluginId` → 用户设置保留；新版本新增 `settings` 字段按 manifest 默认值补齐；删掉的字段忽略；**不自动迁移字段**（作者需要兼容就在 JS 里读旧值并写新值） |
| 存储 | `ctx.storage` 保留（按 `pluginId` 分文件），卸载才删 |
| 布局 | `layout.json` 按比例位置保留；新版本 `minSize` 大于当前尺寸 → 宿主钳到下限 |
| 回滚 | 索引仓库 Release 资产只增不删；索引条目带 `history`（旧版本列表）；「已安装」页「版本…」入口可选版本回滚或重装（允许降级与同版本重装；下架版本拒绝）；内置插件不从市场更新 |
| 内置插件 | 永久保留 id，**不从市场更新**（仍随 app 发布），避免「内置 vs 市场」谁生效的复杂性 |
| 应用版本耦合 | `minAppVersion` 不满足 → 不给装 / 不给更，显示提示；不静默装 |
| 失败清理 | 下载超时 / sha 不符 / 解压失败 / 校验不过 → 旧版本原样保留，给一行状态提示 |

## 六、安全前置：R8 隔离（P0）

市场改变了威胁模型：现在是「自己写的插件」，开放后是「陌生人写的 JS」。**现有边界**（见 42 第三节、
research/00 R8）：所有插件共享同一页面，`pluginId` 由插件自报不可验证 → 任何市场插件能冒用别人的 id
读写设置/存储、用别人声明的权限、旁听同页桥调用。开放市场前必须消除。

**方向（用户已拍板）**：先隔离再开市场——每插件独立 `iframe`（独立 origin），宿主按消息来源反推真实 `pluginId`。

### 6.1 spike 已实测的结论（2026-12-16，`ScreenMate.App.exe --isolation-probe [N]`）

| 事实 | 实测结果 |
|---|---|
| 每插件独立虚拟主机 | `https://p-<id>.screenmate.local` 可由宿主动态映射，60 个主机映射 ~1ms，3/30/60 全 PASS |
| **目录映射的虚拟主机不触发 `WebResourceRequested`** | 拦截次数 = 0（frame.html 404）→ **插件主机不映射目录**，全部请求由 `WebResourceRequested` 返回（宿主完全掌控 frame.html / 响应头 / 路径校验，不给插件目录写生成文件） |
| iframe 内 `window.chrome.webview` | 可用；消息到达 **`CoreWebView2Frame.WebMessageReceived`**（不是 `core.WebMessageReceived`），`e.Source` = iframe URL（`https://p-<id>.screenmate.local/__sm/frame.html`）→ 用 source host 反推 pluginId，**payload 里的 `forgedId` 不参与归属** |
| 宿主 → 插件 | **`CoreWebView2Frame.PostWebMessageAsJson`** 直接送到指定 frame（frame.ack 全到）；`core.PostWebMessageAsJson` 只到顶层文档、不直达 iframe；父页面 `iframe.contentWindow.postMessage` 转发也可用（兜底） |
| frame 配对 | `core.FrameCreated` 给 `CoreWebView2Frame`（`Name` 取 iframe 的 `name` 属性，建议 `sm-<id>`）；身份仍以 `e.Source` 的 host 为准 |
| 跨源隔离 | iframe 读父页面 DOM 抛 `SecurityError`；看不到父页面的 `ScreenMate` / `PluginHost` 全局；localStorage 按 origin 隔离（读不到别的插件写的 key） |
| 宿主目录映射 + CSP | `frame-src` 的通配符只能是**最左标签**（`https://p-*.screenmate.local` 不合法 → 必须 `https://*.screenmate.local`），否则 frame 被静默拦下 |
| 规模 | 60 iframe 全部加载 ~2.2s；消息通道（hello / relay / frame 直推 / localStorage 跨源读）360 条全对 |

### 6.2 实装（P0 已完成，2026-12-16）

| 环节 | 落点 | 做法 |
|---|---|---|
| 主机名 | `Plugins/PluginHostNames.cs`（纯逻辑 + 单测） | `p-<label>-<hash8>.screenmate.local`；label 小写、非 `[a-z0-9]` 折成 `-`、截断 24 字；hash = SHA-256(id) 前 8 位（防 `.` `_` `-` 清理后撞名）；`PluginHostMap` 负责 host ⇄ id 双向查表 |
| 文件服务 | `App/Hosting/PluginFrameHost.cs` | 插件主机**不映射目录**；`WebResourceRequested` 按 host 解析插件目录：`/__sm/frame.html` 返回宿主生成的文档（**真实 `Content-Security-Policy` 响应头**：`default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; connect-src 'none'; frame-ancestors https://screenmate.local`）、`/__sm/sdk.js` 取 `web/js/plugin-frame-sdk.js`、`/__sm/tokens.css` 取 `web/css/tokens.css`，其余按插件目录读（拒绝 `..` / 反斜杠 / 盘符 / 越界，按扩展名给 MIME） |
| 身份 | `PluginFrameHost.OnFrameMessageAsync` + `Core/Bridge/BridgeDispatcher.cs` | `CoreWebView2Frame.WebMessageReceived` 的 `e.Source` host → `PluginHostMap.ResolvePluginId` → `BridgeCaller.ForPlugin(pluginId)`：**覆盖 payload 里的 pluginId**；插件不能调 `layout.*`；`net.fetchSecret` 仍仅内置插件 + 白名单 + 频率 |
| 宿主页面 | `PluginFrameHost` / `DashboardHost.OnWebMessageReceived` | 顶层 `screenmate.local` 的桥只允许 `BridgeCaller.HostPageMethods`（布局类 + `log`），其余方法返回「方法不可用」 |
| iframe 导航守卫 | `PluginFrameHost.OnFrameCreated` | 每个 frame 的 `NavigationStarting` 只许停在它自己的 `/__sm/frame.html`（含 about:blank），其余取消并记日志；`NewWindowRequested` 仍一律拦 |
| 插件 SDK | `src/frontend/js/plugin-frame-sdk.js`（宿主在 `/__sm/sdk.js` 提供） | **对外 `ctx` 契约不变**（`root / settings / size / plugin / theme / appearance / bridge / storage / setInterval / light` + 生命周期回调 + 状态补发）；桥走 iframe 内 `window.chrome.webview.postMessage`（宿主按来源归属，SDK 不带 pluginId）；托管定时器 / 动画预算（`sm.animBudget`）/ 自然内容高度上报（`content.height`）/ 光源上报（`parent.postMessage`）都在 SDK |
| 页面侧 | `src/frontend/js/plugin-host.js` 重写 | 只建卡片外壳 + 摆 iframe（`name=sm-<id>`、`src=https://{host}/__sm/frame.html`）+ 中继状态（`sm.state / sm.settings / sm.size / sm.appearance / sm.inputMode / sm.visible / sm.paused / sm.themeVars / sm.animBudget`）；按 `event.source` + `event.origin` 校验 iframe 消息来源（ready / error / light / anim.state / content.height）；**顺序变化时也不移动卡片节点**（用 CSS `order` 排序；移动 iframe 会重载它，2026-12-19 真机事故后定为硬线，见 docs/design/23 §4.9） |
| 布局高度 | SDK `content.height` + `plugin-host.setLayoutMode` | 网格模式：SDK 量「自然内容高度」（临时关 `data-fill` 同步量）→ 父页面把 iframe 高度设成它（行内 `height`），并作为布局编辑器的最小高度；自由布局：iframe 撑满卡片（`data-fill=1` + `html[data-fill=1] .sm-scope{height:100%}`） |
| 动画预算 | `effects.js` + SDK | 页面拿不到 iframe 里的 Animation → SDK 上报是否在跑动画，`effects.js` 按档位给前 N 张发 `allowed=true`、其余 `false`（SDK 负责 pause/play） |
| 主题 | `dashboard.js` applyHostTheme → `PluginHost.setThemeVars` | 强调色覆盖的 CSS 变量中继进 iframe（tokens.css 默认值之外的宿主强调色） |
| 页面 CSP | `src/frontend/index.html` | `script-src 'self' https://screenmate.local`（去掉 `blob:`）、`frame-src https://*.screenmate.local`、默认源去掉 `screenmate.user.local`；`screenmate.user.local` 目录映射删除 |
| 压测探针 | `Diagnostics/PerfProbe.cs` | `--perf-probe` 不再用页面合成 blob 插件，改为在临时目录生成 n 个真实插件目录（manifest 走完整校验）→ 走同一条 iframe 隔离链路 |

**实测（2026-12-16，Debug 构建）**：
- `--isolation-probe 3/30/60` 全 PASS（独立 origin / `e.Source` 归属 / 跨源隔离 / frame 直推 / localStorage 跨源读全对）；
- `--plugins-probe`：7 个内置插件 `ready=7`、`frames=7`、`errors=[]`，`CollectFrameReportAsync` 读到各插件内容
  （clock 时间 / calendar 月历 / countdown / lamp「已开灯」+ 光源生效 lights=1 / sysmon / weather 降级文案）；
- `--perf-probe 100`（1920×1080）：`cards=100 / ready=100 / errors=[]`、帧时间 p50 8.3ms / p95 8.5ms、
  长任务 1 次（184ms 加载期）、页面 JS 堆 41MB；
- 单测：`PluginHostNamesTests` + `BridgeCallerTests` 新增；`tools/check.ps1` 全绿。
- 未做：真 4K 显示器目检；自由布局拖拽 / 编辑模式的真机手测（建议发版前跑一遍 `--dev-sim --edit-layout` 冒烟或真机目检）。

## 七、目录治理规则（写进 CONTRIBUTING）

- **id 所有权**：先到先得；禁止抢注他人项目名；作者失联 6 个月且无响应 → 经维护者同意可由他人接手；
  内置 7 个 id 永久保留；id 与目录名一致（42 规范）。
- **作者身份**：= GitHub 账号（非加密验证，但留下可追责记录）；署名以 manifest `author` 为准。
- **许可**：manifest `license` 必填（SPDX）；仓库根放 LICENSE 与免责说明；
  不接受无法说明来源 / 侵权的代码或素材。
- **下架**：`blocklist.json` 一条记录即可撤下（客户端下次拉索引时生效，已安装版本被禁用）；
  恶意 / 违法内容直接进 blocklist，不等版本迭代。**撤下比上架更重要**。
- **不做的治理**：评分、评论、下载量统计、插件依赖解析、付费、作者仓库自动同步。

## 八、网络与降级（国内可达性）

- `raw.githubusercontent.com` / release 资产在部分网络不通：索引缓存（见第三节）+ **手动导入
  `.ScreenMate` 兜底**保留；索引基地址可替换，任何镜像站 / 第三方可自建（脚本开源），不增加你的维护。
- GitHub 请求失败时市场区域显示「暂时无法连接，可稍后重试 / 手动导入插件包」，不阻塞设置窗口其它功能。

## 九、明确不做

服务器 / 后端 / 用户账号 / 评论评分 / 付费 / 插件依赖 / post-install 脚本 / 插件市场账号体系 /
作者仓库自动同步 / 内置插件走市场更新。

## 十、分阶段与验收

| 阶段 | 内容 | 验收 |
|---|---|---|
| **P0 安全前置（✅ 2026-12-16 已完成）** | R8 隔离（每插件 iframe + 消息来源反推 `pluginId`，见 §6.2）+ 宿主页面桥白名单 + 内置插件迁移 + 100 卡性能回归（`--perf-probe`） | 已验证：`BridgeCallerTests`（伪造 id 被覆盖 / 插件不能调 layout / 页面白名单）；`--plugins-probe` 7/7 ready；`--isolation-probe` PASS；`--perf-probe 100` p95 8.5ms、0 错误；`check.ps1` 全绿 |
| **P1 市场 MVP（✅ 2026-12-16 已发布 v1.20.0）** | 索引仓库 + `publish.yml` + `index.json` + 客户端市场页（浏览 / 安装 / 更新 / 撤下）+ 安装器升级替换 + 单测（索引解析 / 版本比较 / sha 校验 / 升级回滚 / 断网缓存） | 用本地假索引（目录 / 本地 HTTP）跑通安装 → 更新 → 撤下；真机 `--dev-preview` 操作一次；无索引时降级正常 |
| **P2 体验（✅ 2026-12-16 已发布 v1.21.0）** | 历史版本回滚入口（索引 `history` + `PluginVersionPickerWindow` + `PluginMarketService.InstallVersionAsync`）、截图（manifest 可选 `screenshot` + 索引 `screenshotUrl` + 展示页显示）、Pages 展示页（`site/` + `pages.yml`）、作者 GitHub Action 模板（`templates/plugin-ci.yml`） | `check.ps1` 全绿 + 用新版本号走一次完整发版 |

## 十一、待确认 / 待办

1. ~~WebView2 虚拟主机按插件动态映射方案是否可行~~ → **已落地**（见 §6.1 / §6.2）。
   剩余：真 4K 目检 / 自由布局拖拽与编辑模式手测（建议发版前做）。
2. ~~索引仓库的仓库归属与名~~ → **用户拍板（2026-12-16）**：公开仓库 `ScreenMate-Plugins`
   （maikurakiandme 名下）；Pages 留到 P2 再定。
3. ~~`CONTRIBUTING.md` 与 `blocklist.json` 初稿~~ → **我起稿、用户审**（初稿已生成在 `dist/ScreenMate-Plugins/`）。
4. ~~P0 改动未发版~~ → **已随 v1.19.1 发布（2026-12-16）**，本机增量升级实测通过（delta 4.5s，1.19.0→1.19.1）；开发版号推进到 `1.19.2-dev`。
5. 真机目检遗留：网格模式卡片高度（改由插件内容自然高度驱动）与自由布局拖拽 / 编辑模式手测——下次开应用时顺手看一眼。
6. **P1 市场 MVP 实装（2026-12-16，客户端侧完成）**：
   - 核心层（`ScreenMate.Plugins`）：`PluginMarketIndex`（`index.json` 强校验 + `PluginBlocklist`）、
     `PluginMarketRules`（过滤 / 版本比较 / 人话权限与分类 / 搜索筛选）、`PluginMarketClient`
     （ETag 缓存 + 断网退缓存 + sha256 校验 + 本地目录源）、`InstalledPluginStore`
     （`installed-plugins.json`：来源 / 版本 / sha256）、`PluginMarketService`（检查 / 安装 / 更新 /
     下架名单禁用）；`PluginInstaller` 升级替代（备份→换新→读回校验→失败回滚）+ sha256 / id / 版本校验；
     `PluginService.ImportMarketPackage` / `Disable` / `InstalledRecord`。
   - App 层：`Coordinators.PluginMarketCoordinator`（市场源解析：默认 raw 地址 / `--market-source` 本地目录或镜像 URL）、
     `AppPaths.PluginMarketRoot` / `InstalledPluginsFile`、`UpdateConfiguration.PluginMarketIndexUrl` /
     `PluginMarketBlocklistUrl`、设置 → 插件页两段（已安装：来源徽标 + 「更新到 vX」；插件市场：
     搜索 / 分类 / 确认框展示人话权限 / 打开即静默检查 + 「检查更新」/ 断网降级文案）；
     探针 `--market-probe <本地假索引目录>`；`CommandLineOptions.MarketSource`（`--market-source`）。
   - 索引仓库文件初稿：`dist/ScreenMate-Plugins/`（README / CONTRIBUTING / blocklist.json / plugins/README.md /
     `.github/workflows/publish.yml`）；构建脚本 `tools/build-market-index.py`（打包 + 生成 index.json +
     校验 blocklist；与 `check-plugins.py` 一起由 workflow 从主仓库拉取，固定 `SCREENMATE_TOOLS_REF`）。
   - 实测：`PluginMarketTests` + `PluginInstallerTests` 升级/回滚 + `CommandLineOptionsTests` 全绿；
     `tools/build-market-index.py` 真目录试跑（模板改 id 的示例插件打包 + index 生成）；
     `ScreenMate.App.exe --market-probe <假索引目录>` → 检查 / 安装 / 无索引降级 全 PASS（退出码 0）。
   - **发布（2026-12-16）**：已随 **v1.20.0** 发布（本机增量实测 delta 5.94s，1.19.1→1.20.0）；
     索引仓库 `ScreenMate-Plugins`（公开）已上线，workflow 已固定在一安装了构建脚本的 commit
     （`4bdafd59fb427d605e4f6592dc3574ab42ae04bc`），首次运行成功生成空市场 `index.json` 与滚动 Release `plugins-latest`。
   - **后续可选**：P2 体验已随 **v1.21.0** 发布（2026-12-16；本机增量实测 delta 4.62s，1.20.0→1.21.0）——
     `screenshot` 可选字段（42 §二 + `check-plugins.py` + `PluginManifestParser` + 索引 `screenshotUrl`）、
     索引 `history` 与客户端「版本…」回滚 / 重装（`PluginMarketRules.AvailableVersions` /
     `PluginMarketService.InstallVersionAsync` / `PluginVersionPickerWindow`）、
     展示页 `site/` + `pages.yml`、作者模板 `templates/plugin-ci.yml`；
     `build-market-index.py` 改成确定性打包（固定时间戳）+ 历史合并 + `--raw-base`；
     Pages 已启用（2026-12-16，`pages #2` 通过）；
     首个第三方插件进市场时走一遍完整链路（PR → 门禁 → Release → 客户端安装 / 版本回滚）；
     规则变更时 Sync：改主仓库 `tools/check-plugins.py` / `build-market-index.py` 后把 workflow 的 ref 改成新 commit/tag。
