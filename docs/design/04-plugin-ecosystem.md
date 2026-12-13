# 04 插件生态（net.fetch + 内置插件扩充 + 模板）

> 状态：**已确认**（2026-11-18，M5）。M4 把「能装插件」做完了，M5 让「装完有东西可看、普通人也能写插件」成立。
> 前置：M1–M4 已落地接管闭环、过界手势、壁纸层、插件导入/排序/卸载。

## 结论

- **补齐 `net.fetch` 桥**：v1 权限白名单里写了 `net`，但宿主一直没实现 → 任何需要联网的插件都做不出来。实现它，
  并把 URL 校验、超时、响应体积上限、内网地址拦截放进宿主（插件不可信到能扫内网）。
- **内置插件从 2 个扩到 6 个**：时钟、系统监控之外，补**月历、倒数日、待办、天气**——覆盖「看时间 / 看安排 / 看进度 / 看外面」四类副屏刚需。
  （后续 v1.1.0 再加 **Token 用量** → 现有 7 个内置插件，见 docs/design/12。）
- **随包插件模板**：`templates\plugin-template\`（含 manifest/index.js/style.css/说明），设置窗口给一个「打开模板目录」按钮，
  普通人复制 → 改名 → 改 id → 打包（`tools\package-plugin.ps1`）→「导入插件…」装上，全程不碰命令行。
  （「从目录安装…」入口 2026-12-13 移除：与导入插件包重复；插件层的 `InstallFromDirectory` 保留为底层能力。）
- **写法文档**：在插件 API 文档里补「5 分钟写出你的第一个插件」，README 同步。
- **不做（v1）**：插件市场、在线安装、插件依赖、插件更新、多城市天气、网页壁纸（见「推后项」）。

## net.fetch 契约

请求（插件 → 宿主）：

```json
{ "method": "net.fetch", "params": { "url": "https://…", "method": "GET", "headers": {}, "body": null, "timeoutMs": 10000 } }
```

响应：

```json
{ "ok": true, "status": 200, "contentType": "application/json", "body": "…", "error": null }
```

边界（宿主强制，插件绕不过）：

| 约束 | 取值 | 理由 |
|---|---|---|
| 协议 | 仅 http / https | 不给插件 `file://`、本地管道等入口 |
| URL 凭据 | 不允许带账号密码 | 避免把凭据写进插件 |
| 内网地址 | 默认拒绝（localhost / 10. / 172.16-31 / 192.168 / 169.254 / fc00:: / fe80:: / *.local） | 防止插件借宿主扫内网 |
| 超时 | 默认 10s，上限 30s | 防止插件把副屏卡死 |
| 响应体积 | 上限 2MB | 防止大响应吃内存 |
| 全局开关 | `settings.json` 的 `NetProxyEnabled`（默认开） | 用户一键断网 |
| 权限 | 插件 manifest 需声明 `net` | 与其他桥方法同一套校验 |

实现落点：`Core/Net/NetProxy.cs`（纯逻辑，可单测）→ `App/Hosting/BridgeDispatcher.cs` 支持异步桥方法 → `App/App.xaml.cs` 注册。

## 内置插件清单

| 插件 | id | 尺寸 | 权限 | 说明 |
|---|---|---|---|---|
| 月历 | `calendar` | 2×2 | — | 当前月日历，今日高亮，跨月自动翻页 |
| 倒数日 | `countdown` | 2×1 | — | 事件名 + 日期（宿主设置里配），显示剩余天数 |
| 待办 | `todo` | 2×2 | — | 清单存插件设置（`settings.set` 写数组）；解锁光标时可勾选 |
| 天气 | `weather` | 2×1 | `net` | 城市 → open-meteo 地理编码 → 当前温度/天气码；离线或失败时显示占位 |

- 倒数日 / 天气的配置项走**宿主设置表单**（manifest.settings）→ 符合「副屏纯展示、配置在设置里做」的定位；
- 待办是唯一带自身交互的插件：默认锁定态不可点，按住 Alt 解锁后可勾选。

## 插件模板

- 位置：`templates\plugin-template\`（随包输出到 `templates\plugin-template\`）。
- 内容：`manifest.json`（最小可用）、`index.js`（IIFE + 生命周期示例）、`style.css`、`README.txt`（四步改成自己的插件）。
- 使用：设置 → 插件 → 「打开模板目录」→ 复制一份 → 改 `id`/`name` → 「从目录安装…」。

## 验证

- 单测：`NetProxy` URL 校验（协议、凭据、内网地址各一例）、体积上限、异步桥方法的权限与错误回传。
- 真机：`--dev-preview` → 日志「已加载插件 6 个」→ 页面自检 `plugins=6` → 天气插件回读温度或占位。

实测结果（2026-11-18）：

1. 内置插件 6 个全部加载（calendar / clock / countdown / sysmon / todo / weather），月历自检 `calendarCells=30`；
2. `net.fetch` 桥实测可用：地理编码请求返回 200（`geocoding-api.open-meteo.com`）；
3. **本机网络出口到 `api.open-meteo.com`（OVH IP 51.81.167.44）不可达** → 天气插件在本机走降级路径（显示占位或上次缓存）。
   这是网络出口问题，不是代码问题；在能访问该接口的网络下会正常显示温度。天气插件因此做了缓存 + 优雅降级；
4. 单测 98 项全过（含 URL 校验、异步桥权限、回环地址显式放行时的真实 HTTP 取数）。

## 推后项（记录理由）

- **网页壁纸**：**已解决，见 docs/archive/06-web-wallpaper.md**——不做分层窗口（WPF layered 透明窗口不渲染 HwndHost/WebView2），
  改用仪表盘壁纸层内 `<iframe>`（单窗口单 WebView2），覆盖本地 html / 自托管 / 允许嵌入的站点。
- **宿主第三方应用窗口搬运**：视觉验证需要真实副屏或虚拟显示器，当前无屏环境只能盲写逻辑。
