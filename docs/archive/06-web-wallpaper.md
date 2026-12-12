# 网页壁纸（壁纸层挂 <iframe>）

> ⚠️ **已退役（2026-12-12）**：网页壁纸功能已按用户要求**整体删除**（视频壁纸同批删除），
> 壁纸只剩「单张图片 / 图片文件夹轮播」。本文件保留决策历史，**不要照着实现**。
> **仍然有效的部分**：WebView2 虚拟主机挂本地素材目录的做法（现行壁纸仍走 `screenmate.wall.local`）。

> 状态：**已确认并实现**（2026-11-18，M7；用户确认方案 A 后落地，实测见文末）。目标：副屏背景可以是一个网页（自制动态壁纸、内网面板、允许嵌入的站点）。
> 这是 v1 范围内最后一个内容类型；架构上有两条路线，本文给出结论与取舍。
> （注：下文关于「v2 专业模式合成器」的推演已随专业模式路线作废而失效，保留为决策历史。）

## 结论（推荐方案 A）

**网页壁纸 = 仪表盘壁纸层挂 `<iframe>`（单窗口、单 WebView2）。** 不做「底层网页窗口 + 透明仪表盘」的分层架构。

- 素材判定扩展：`http(s)://` 开头 → 网页壁纸；本地 `.html/.htm` 文件也支持（经既有虚拟主机 `screenmate.wall.local` 提供）；
- 多个网页（每行一个 URL）按既有轮播间隔切换，复用 WallpaperCatalog 的 Advance 轮播；
- 页面在锁定态 `pointer-events: none`（纯展示），过界手势解锁时可交互（滚动/点击），插件卡片始终在上层；
- 场景天然支持：`WallpaperPath` 快照已覆盖 URL。

## 备选对比（为什么不是分层窗口）

| 方案 | 做法 | 问题 |
|---|---|---|
| **A. iframe 壁纸层（推荐）** | 壁纸层 `<iframe>` 指向网页，插件网格叠在上面 | 个别站点禁止嵌入（见「限制」）；但覆盖真实用例，零架构改动 |
| B. 双窗口分层 | 底层全屏 WebView2 跑网页；上层仪表盘窗口透明，叠插件 | **被 WPF airspace 打死**：透明窗口走 per-pixel layered（`AllowsTransparency`），而 HwndHost（WebView2 WPF 控件就是 HwndHost）在 layered 窗口里不渲染——仪表盘做不到透明叠加 |
| C. WebView2 composition + DirectComposition | 网页以 DComp visual 合成，仪表盘可透明 | 可行，但要自建 visual 树 + 输入路由，是 v2「专业模式合成器」的同款基建——现在为壁纸做一遍是重复投资，v2 时反而要拆掉重来 |
| D. 网页直接当整屏 | 网页全屏，不做插件叠加 | 丢掉插件体系，与产品定义冲突 |

方案 B/C 的教训都指向同一个事实：**在单窗口 WebView2 里解决，是当前架构下唯一不打架的做法**。

## 覆盖与限制（诚实清单）

**覆盖**（真实用例基本都在这）：

- 自制 / 自托管的动态壁纸 HTML（粒子、动画、时钟屏保）——本地 `.html` 直接支持；
- 内网面板 / 监控大屏 / 数据看板（Grafana 等大多允许嵌入）；
- 视频站的 **embed 播放页**（`youtube.com/embed/…`、`player.bilibili.com/…`，这类页面本就为嵌入设计）；
- 允许嵌入的普通站点。

**限制**（浏览器标准行为，绕不过）：

1. 站点返回 `X-Frame-Options: deny/sameorigin` 或 CSP `frame-ancestors` 拒绝时，iframe 显示空白/错误页——**这是站点的意愿，不绕**；
   iframe 的 load 事件无法可靠区分「加载成功」与「被拒嵌入」，**不做假检测**，在设置提示里写清楚；
2. `http://` 页面嵌在 `https://screenmate.local` 页面里属于混合内容，会被 Chromium 拦——内网老站点受影响，文档说明（建议用 https 或本地 html）；
3. 页面自身的动画/GPU 成本由页面决定（与视频壁纸同量级）；复杂页面卡了是页面的事，不另做节流。

## 实现要点（确认后落地）

| 改动 | 位置 | 内容 |
|---|---|---|
| 素材判定 | `Content/WallpaperCatalog.cs` | `http(s)://` 前缀 → `WallpaperKind.Web`；`.html/.htm` → Web；`WallpaperItem` 的 URL 语义（本地文件仍走虚拟主机 URL）；多行输入拆成多个 Web 项进轮播 |
| 推送 | `App/Hosting/WallpaperHost.cs` | `kind="web"` 时推页面 URL（本地 html 拼虚拟主机地址），轮播逻辑复用 |
| 页面层 | `frontend/js/dashboard.js` | `wallpaperChanged` 的 `kind==="web"` → 清 `<video>`/背景图，挂 `<iframe allow="autoplay; fullscreen; encrypted-media">`；锁定态 `pointer-events:none`，解锁时 auto（监听 `inputModeChanged`） |
| 设置界面 | `App/SettingsWindow.xaml.cs` | 壁纸框接受 URL；文件过滤器加 `*.html`；提示文案区分「网页壁纸：N 个地址」+ 嵌入限制说明 |
| 文档 | `docs/design/02`/README | 网页壁纸的用法与限制（禁止嵌入 / 混合内容） |

**验证**：单测（URL/本地 html 判定、多 URL 轮播、Advance 复用）；真机 `--dev-preview` 挂本地动画 html 自检 `iframe` 在位 + 截图；场景里换网页壁纸回归。

### 实测通过（2026-11-18，开发预览环境 + 单测 110 项）

1. 文件夹含 2 个动画 html → 日志「壁纸：Folder，素材 2 个」「壁纸切换：wall1.html（web）」，自检 `wallpaper: web:https://screenmate.wall.local/wall1.html`（iframe 在位）；
2. 5s 轮播：wall1 → wall2 按间隔切换（与图片/视频同一套 Advance 机制）；
3. 窗口截图确认：网页满屏铺底（“WEB 壁纸 ①”动画页），6 个插件卡片叠在上层正常渲染（`.grid` 空白区不吃指针，点击可穿到网页层）；
4. URL 判定与多地址拆分（空格/换行分隔、非 URL token 过滤）单测覆盖；锁定态 pointer-events:none / 解锁可交互逻辑落地。

实测备注：全屏截图第一次抓到了桌面上其他窗口（浏览器），已删除并改为按窗口句柄 PrintWindow 精确截图——验证截图只应包含本应用窗口。

## 不做（本轮）

- 绕过 X-Frame-Options 的任何手段（含代理改头）——尊重站点意愿，且那是「抓取器」不是「壁纸」；
- 网页壁纸内的 JS ↔ 插件通信（iframe 跨源，v1 无此需求）；
- 网页壁纸的交互转发（解锁后页面自己吃指针事件，够用）。
