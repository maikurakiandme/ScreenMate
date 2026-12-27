# 12 Token Plan 用量插件（宿主代持密钥 + 多 provider 分块）

> 状态：**已确认**（2026-11-28，用户拍板：宿主代持密钥 / 仅 API Key / 单插件多 provider / 显示倒计时与阈值预警）。
> 目标：新增内置插件 `token-usage`，在副屏显示 MiniMax（M Plan）与小米 MiMo（Token Plan）的当前用量与余量。

## 结论

- **新内置插件 `token-usage`（2×2）**，内含 MiniMax、MiMo 两个 provider 分块；未配置密钥的 provider 不显示。
- **密钥由宿主代持**：DPAPI(CurrentUser) 加密存 `%APPDATA%\ScreenMate\secrets\<pluginId>.json`，**永不进入插件 JS**。
  插件只通过新桥方法 `net.fetchSecret` 让宿主「带着密钥发请求」，拿回的是响应体，不是密钥。
- **鉴权只用 API Key**：MiniMax 订阅 Key（`sk-…`）、MiMo Token Plan Key（`tp-`/`ttp-`）。
  设置窗口提供「打开控制台」按钮 + 复制指引文案；不做 OAuth、不做 Cookie 网页登录（理由见「鉴权方式取舍」）。
- **用量条用官方主题色**：MiniMax 渐变 `#FF6452 → #9A0010`；MiMo `#FB8147`。
- **卡片显示**：已用百分比 + 剩余量 + 重置/到期倒计时；剩余 < 10% 加预警徽标（条本身保持品牌色）。
- 不做：按量付费余额、日/周趋势图、网页登录。

## 为什么密钥必须放宿主侧

插件全部跑在**同一个 WebView2 页面**里，且 `pluginId` 由插件自己声明（`bridge.call` 的 params 里带）：

- 任何导入的第三方插件只要伪造 `pluginId` 就能 `settings.get` 读走别的插件的设置——若把 Key 放插件设置，Key 等于公开给任何插件；
- 即使 Key 只在插件 JS 里用一次，同页插件可以包一层 `ScreenMate.bridge.call` 拦截带 `Authorization` 头的请求。

结论：v1 信任模型（本地即信任）不足以覆盖「用户会导入别人做的插件」这一产品事实。**宿主代持 + 域名白名单**是唯一能让 Key 不落进页面的做法。

## 宿主新增能力

### 1. 密钥存储（`ScreenMate.Core/Secrets/SecretStore.cs`）

| 项 | 取值 |
|---|---|
| 位置 | `%APPDATA%\ScreenMate\secrets\<pluginId>.json`（按插件分文件，卸载插件即删） |
| 加密 | `ProtectedData.Protect(..., DataProtectionScope.CurrentUser)`（net10.0-windows 内置，**不引新依赖**） |
| 存的内容 | 只有密文 + `updatedAt`，**没有明文** |
| 读 | `TryGet(pluginId, key)` → 明文只在宿主进程内短命存在，用完即弃 |
| 元数据 | `GetMetadata(pluginId)` → `[{key, label, configured, updatedAt}]`，**不含明文、不含掩码片段**（掩码片段会泄漏长度与前后缀） |

### 2. manifest 扩展：`secrets[]` + `hosts`

```json
"secrets": [
  {
    "key": "minimaxKey",
    "label": "MiniMax 订阅 Key（M Plan）",
    "consoleUrls": [
      { "label": "国内控制台", "url": "https://platform.minimax.cn/console/plan" },
      { "label": "国际控制台", "url": "https://platform.minimax.io/console/plan" }
    ],
    "probeUrl": "https://www.minimax.cn/v1/token_plan/remains",
    "hosts": ["www.minimax.cn", "api.minimax.cn", "www.minimaxi.com", "api.minimaxi.com", "www.minimax.io", "api.minimax.io"]
  }
]
```

- `hosts`：**带密钥请求的域名白名单**（精确匹配，忽略大小写）。不在名单里的域名 → 宿主直接拒绝，避免插件把 Key 外传。
- `probeUrl`：设置窗口「测试连接」用的探测地址（可省）。
- 向后兼容：老 manifest 没有 `secrets` 字段照常加载（解析器给空列表）。

### 3. 新桥方法

| 方法 | 权限 | 参数 | 返回 |
|---|---|---|---|
| `secrets.list` | `net` | 无 | `[{key,label,configured,updatedAt}]`（只读元数据） |
| `net.fetchSecret` | `net` | `{secret, url, method?, headers?, body?, timeoutMs?}` | `{ok,status,contentType,body,error}` |

`net.fetchSecret` 的宿主侧约束（在 `NetProxy` 之上再加）：

1. 目标 URL 的 host 必须在**该插件 manifest 为该 secret 声明的 `hosts`** 里，否则拒绝；
2. 必须 https；
3. 密钥以 `Authorization: Bearer <secret>` 注入（可在参数里换 header 名/前缀，默认 Bearer）；
4. 其余边界沿用 `NetProxy`（禁内网、超时 ≤30s、响应 ≤2MB、URL 不带凭据）；
5. **响应体回传前不记录任何含密钥的请求头**（日志只记 URL + 状态码）。

### 4. 设置窗口 UI（设置 → 插件 → Token 用量）

每个 secret 渲染成：

```
MiniMax 订阅 Key（M Plan）
[••••••••••••••••••••]  [显示/隐藏]   ← PasswordBox
[打开控制台] [测试连接] [清除]
提示：登录 platform.minimaxi.com → 订阅管理 → 复制「订阅 Key」
```

- 明文**不进** `plugin-settings\*.json`（那是明文 JSON，只放非敏感设置）；
- 保存时机：点设置窗口「保存」时统一写盘（DPAPI 加密）；
- 「测试连接」= 宿主用该 secret 请求 `probeUrl`，回显状态码与解析后的错误（401 → 「Key 无效或地区不匹配」）；
- 「清除」= 删掉该条密文。

## 数据契约（两家不同结构，插件侧各自解析）

### MiniMax（M Plan）

- 接口：`GET {base}/v1/token_plan/remains`，`Authorization: Bearer <订阅Key>`
  - base：国内 `https://www.minimax.cn`（官方文档示例）或 `https://api.minimaxi.com`；国际 `https://www.minimax.io`
  - 旧地址 `https://www.minimaxi.com/v1/api/openplatform/coding_plan/remains` 仍可用 → 作为备选依次重试
- 响应（2026-06-01 后的形态）：

```jsonc
{
  "model_remains": [
    {
      "model_name": "general",              // 只取 general；video 等条目是别的模型
      "current_interval_remaining_percent": 58,   // 5 小时窗口「剩余」百分比
      "end_time": 1764320000000,                  // 毫秒时间戳
      "current_weekly_remaining_percent": 82,     // 周窗口剩余百分比
      "weekly_end_time": 1764900000000,
      "current_weekly_status": 1                 // 1=正常计时 2=周额度已耗尽 3=无周限额（不展示）
    }
  ],
  "base_resp": { "status_code": 0, "status_msg": "success" }
}
```

- **已用% = 100 − remaining_percent**。
- 坑（不做就会算错）：
  1. 旧字段 `current_interval_total_count` / `current_interval_usage_count` 在 2026-06-01 后恒为 0 → 优先用 percent；
  2. `current_interval_usage_count` 这个名字是误导的，它表示**剩余**不是已用；
  3. `model_remains` 里混着 `video` 条目，必须过滤 `model_name == "general"`；
  4. `base_resp.status_code != 0` 是业务错误（HTTP 仍 200），要单独判；
  5. 该接口**未在官方文档公开**（官方只公开控制台页面与 `mmx quota` CLI），存在变更风险 → 解析逻辑放插件侧、出错降级。

### 小米 MiMo（Token Plan）

- 接口（**官方文档化**）：`GET https://token-plan-{cn|sgp}.xiaomimimo.com/v1/platform/token_plan`
  - header：`api-key: <tp- key>` 或 `Authorization: Bearer <tp- key>`（用 Bearer）
- 响应：

```jsonc
{
  "object": "token_plan",
  "plan_code": "lite",
  "period": { "start_at": "2026-11-03 00:00:00", "end_at": "2026-12-03 00:00:00" },  // UTC，无 T 无时区
  "quota": { "total_credits": 4100000000, "used_credits": 2255000000, "remaining_credits": 1845000000 },
  "auto_renew": true,
  "claw_enabled": false
}
```

- 已用% = used / total；余量显示 credits（整数，用「万/亿」缩写）。
- 坑：period 时间是 **UTC 的 `YYYY-MM-DD HH:mm:ss`**，JS `new Date("2026-12-03 00:00:00")` 会当成本地时间 → 必须显式 `+ "Z"` 再解析。

### 统一卡片模型

```
● MiniMax            国内
5h  ████████░░░░  已用 42%  · 剩 58%
周  ███░░░░░░░░░  已用 18%  · 剩 82%
4h12m 后重置 · 2d3h 后重置
─────────────────────────────
● MiMo               Lite
月  ████████░░░░  已用 55%  · 剩 1.8B Credits
11 天后到期（12-03）
```

- provider 标题行：色点（品牌色）+ 名称 + 区域/档位 + 预警徽标（剩余 < 10%）。
- 每家一个「窗口块」：MiniMax 两个（5h / 周），MiMo 一个（月度 Credits）。
- 底部一行：`上次更新 hh:mm`；请求失败时显示上次成功的缓存并标注「（上次更新）」，不空屏。

## 主题色

| 品牌 | 取值 | 来源 |
|---|---|---|
| MiniMax | `#FF6452 → #9A0010` 渐变 | 官方 brand-vi（minimax.cn/brand-vi） |
| MiMo | `#FB8147` | MiMo 官方文档站主强调色（备选：小米品牌橙 `#FF6900`） |

预警不用红色覆盖品牌色，改为角标徽标（避免与「已用」的填充色语义打架）。

## 刷新策略

- 刷新间隔：默认 5 分钟（插件设置 `refreshMinutes` 可调，1–60）。
- 首次加载立刻拉一次；`onVisibilityChanged(false)` → 停表；恢复可见 → 立刻拉一次再起表（对齐天气插件的写法）。
- 并发保护：`inFlight` 标志位，避免慢请求叠加。
- 缓存：`localStorage` 存最后一次成功结果 + 时间戳，仅用于失败降级。

## 鉴权方式取舍

| 方式 | 结论 | 理由 |
|---|---|---|
| API Key 粘贴 | **采用** | 两家都支持、长期有效、合法、实现简单 |
| MiniMax 官方 OAuth 设备码（RFC 8628 + PKCE，scope `coding_plan`） | 不做 | 需复用 MiniMax CLI 的 `client_id`，等于冒名；可能被限流/失效；且只覆盖 MiniMax 一家 |
| 控制台 Cookie 网页登录 | 不做 | MiMo 控制台 cookie 约 1 天过期 → 副屏天天要重登；内部接口无文档、易变 |

## 落地清单

宿主：

1. `Core/Secrets/SecretStore.cs`（DPAPI 存取 + 元数据）；
2. `Plugins/PluginManifest.cs`：`secrets[]` 解析；`PluginDescriptor` 加 `Secrets`；
3. `App/AppPaths.cs`：`SecretsRoot`；
4. `App/App.xaml.cs`：注册 `secrets.list` / `net.fetchSecret`（含域名白名单与 https 校验）；
5. `App/SettingsWindow.xaml.cs`：secret 字段 UI（PasswordBox / 显示切换 / 打开控制台 / 测试连接 / 清除），随「保存」写盘。

插件：

6. `plugins/token-usage/{manifest.json,index.js,style.css}`。

测试与文档：

7. 单测：SecretStore 往返 / 插件隔离 / 元数据不含明文；manifest `secrets` 解析；域名白名单拒绝。
8. 文档：本文；`02-plugin-api-v1.md` 补 `secrets[]` 与新桥方法；`01-v1-architecture.md` 实现进度；README 插件清单。

## 未做 / 后续

- 不做按量付费余额（MiMo `/v1/platform/balance`、MiniMax `/account/query_balance`）——用户已确认不需要。
- 不做趋势图（MiMo 有 `/v1/platform/usage/daily`，MiniMax 无等价接口 → 两家不对称）。
- 不做多 provider 插件市场化配置（每家一套端点，接入新家需改插件）。

## 实测结果（2026-11-28）

1. **单测 187 项全过**（新增：SecretStore 往返 / 插件隔离 / 元数据无明文 / 文件损坏容错、manifest `secrets` 解析、
   loader 透传密钥声明、内置 id 保留拦截）。
2. **DPAPI 落盘**：设置窗口保存后 `%APPDATA%\ScreenMate\secrets\token-usage.json` 只有密文，
   `grep` 不到明文 Key。
3. **全链路（假 Key）**：设置窗口填 Key → 保存 → 插件 `secrets.list` 拿到 `configured=true` →
   `net.fetchSecret` → 宿主带密钥请求 `https://www.minimax.cn/v1/token_plan/remains` →
   副屏显示「MiniMax：Key 无效或与所选区域不匹配」。
4. **⚠ 发现并修复的坑**：MiniMax 对无效 Key 返回 **HTTP 200 + `base_resp.status_code=1004`**，
   只看 HTTP 状态码会把假 Key 判成「测试通过」。现在设置窗口与插件都会解析业务错误码
   （MiniMax `base_resp.status_code` / MiMo `error.message`），并把 `login fail` 翻译成「Key 无效或区域不匹配」。
5. **插件解析**（离线样本）：新形态（`remaining_percent`）与旧形态（`usage_count` 实为剩余）都算对；
   `current_weekly_status=3`（无周限额）时不显示周窗口；MiMo 的 UTC `YYYY-MM-DD HH:mm:ss` 解析正确。
6. **UI**：设置 → 插件 → Token 用量 渲染正常（掩码输入 / 显示切换 / 国内·国际控制台 / 测试连接 / 清除）。

## 已知风险

- **MiniMax 的额度接口未在官方文档公开**（官方只公开控制台页面与 `mmx quota` CLI），2026-06-01 刚改过一次字段；
  解析逻辑放在插件侧（随应用更新即可修），但仍存在接口再变的可能 → 已做多地址重试与优雅降级（缓存 + 错误提示）。
- **共享页面带来的残留风险**：v1 所有插件跑在同一个 WebView 页面，`pluginId` 由插件自己声明，
  第三方插件可伪造 id 调 `net.fetchSecret` → **读不到密钥，但能读到你的用量数据**。
  彻底解决需要 iframe 沙箱或每插件独立 WebView（v2 议题）。当前缓解：密钥桥仅对内置插件开放 + 内置 id 保留。


## 托盘用量提示（2026-11-29 追加）

> ⚠️ **本节的「托盘提示（tooltip）里显示用量」已被 [docs/archive/24](../archive/24-tray-usage-popup.md) 取代**：
> 系统 tooltip 是 shell 画的比例字体纯文本，三类信息（条形宽度 / 百分比位数 / 厂商名长度）永远对不齐 →
> 2026-12-01 改成**宿主自绘的 WPF 浮窗**（分段五列、像素级对齐、连续渐变细条、低额度用颜色强调）。
> 本节保留为「取数链路」的记录（数据/开关/孪生解析仍然有效），排版部分以 24 为准。

> 需求：未接副屏（正常模式）时，悬停托盘图标在「ScreenMate — 正常模式」下方显示当前用量；
> 插件设置里加开关（有些人不想显示）。文案排版自定，清晰可视化即可。

### 结论

- **用量显示在托盘提示（悬停 tooltip）里**，每个额度窗口一行，每行同时回答两个问题：
  **当前用量**（条形 + 百分比）与**下个周期什么时候重置**（行尾时间）；
  剩余 ≤ 10% 的窗口行尾加 ⚠ 预警；实测文案（真实数据）：

  ```text
  ScreenMate — 正常模式
  □□□□□□□□   0% MiniMax 5h 17:14重置
  ■■■■■■□□  70% MiniMax 周 11-30重置
  ■■□□□□□□  22% MiMo 月 剩 8.6B 12-18到期
  ```

  重置时间用**绝对时间**不用倒计时（v3 追加，用户反馈「想知道下个周期什么时候重置」）：
  倒计时会随抓取时间过期说谎，绝对时间永远准；24 小时内的重置显示时刻（「17:14重置」），
  更远的显示日期（「11-30重置」）；MiMo 的周期结束用「到期」（「12-18到期」）。

- **数据必须由宿主侧取**（关键决策）：正常模式下 WebView2 仪表盘根本不创建
  （`ShowOnScreenAsync` 才 `EnsureReadyAsync`），token-usage 插件 JS 不执行 → 托盘拿不到插件的数据。
  宿主用同一批密钥（DPAPI 代持）自己查；插件 JS 不动，副屏仪表盘仍由它渲染。
- **解析是孪生实现**：`ScreenMate.Core/Usage/TokenUsageParser.cs` ↔ `plugins/token-usage/index.js`，
  规则必须同步（坑清单见上文「数据契约」，两边各有一份单测/离线样本钉住）。
- **开关 = 插件设置 `showInTray`**（boolean，默认开）：设置 → 插件 → Token 用量。
  显示条件：插件未禁用 + 网络代理开启 + showInTray 开 + 至少一家配了 Key；
  **没配 Key 就完全不显示**（没用过这个插件的人不该被打扰）。
- 取数失败回退该家最近一次成功的数据，并标「旧数据 HH:mm」（127 预算不够时退化成「旧数据」、再不够就不加，正文绝不被截）。

### 排版约束（实测过的）

- **Shell 提示会按词自动折行**，折行红线约 50 个半角字符（实测：50 半角的行放得下、
  80 半角的行被拦腰折断；条形是不可断词，超宽时整条被甩到下一行，布局散架）
  → 行宽预算 ≤ 47 半角（最坏：MiMo 行带 ⚠ = 49），宁可「每个额度窗口一行」。
- **为什么条形在行首**（v2 重设计，初版「标签在前」被用户实测否掉）：托盘提示是比例字体，
  「MiniMax 5h」与「MiMo 月」宽度不同，标签在前则条形列/百分比列永远参差；
  等宽条形字形放行首就能让 条形列 / 百分比列（右对齐 3 字符）/ 标签列 三列对齐。
  用量条 8 格（10 格会超行宽预算）。
- **NotifyIcon.Text 上限 127 字符**（.NET 6+ 超长直接抛异常，见微软 breaking change 文档；
  .NET Framework 是 63）→ `TrayUsageFormatter.Compose` 硬截断兜底；
  「旧数据 HH:mm」标记按预算逐级退化（全预警的最坏组合正文优先，宁可不加标记也不截断）。
- **多行靠 `\n`**：系统托盘自带按钮（网络 / 输入法）的 szTip 就是多行文本（真机截图确认按行渲染）；
  ■/□ 在 Shell 字体里等宽但重量不均（实心大、空心小，可接受）；⚠ 渲染成彩色 emoji（警示效果反而合适）。
- MiMo 的「剩 8.6B」用 Credits 短格式（B/M/K，与 JS `formatCredits` 同规则）；
  单位词「Credits」省略（预算有限，语境无歧义）。
- ⚠ 阈值 = 剩余 ≤ 10%（与仪表盘卡片一致）；百分比四舍五入到整数（AwayFromZero，与 JS `Math.round` 对齐）。

### 取数细节

- 轮询粒度 30s；实际取数间隔 = 插件设置「刷新间隔（分钟）」（钳到 1..60，默认 5，与 JS 同规则）；
  设置保存后立即重取（`Kick()`）。
- 端点与备选顺序与 JS `minimaxEndpoints` / `loadMimo` 一致；请求必须过 manifest 的 `urlPrefixes`
  白名单（`PluginSecretPolicy.IsUrlAllowed`，与 `net.fetchSecret` 同一道防线）；
  `Authorization: Bearer <key>` 由宿主注入；401/403（Key 不对）不换域名重试（与 JS 一致）。
- 每次取数在日志记一行「[托盘用量] 提示文字：…」，排查「托盘为什么没显示」时看这里。

### 实现落点

| 层 | 文件 | 职责 |
|---|---|---|
| Core（有单测） | `Usage/TokenUsageModels.cs`、`Usage/TokenUsageParser.cs` | 响应解析（孪生实现） |
| Core（有单测） | `Usage/TrayUsageFormatter.cs` | 用量条 / Credits 短格式 / 文字块 / 127 截断 |
| App（胶水） | `Tray/TokenUsageTrayService.cs` | 读设置 → 带密钥取数 → 解析 → 推托盘（走 RunInBackground） |
| App | `Tray/TrayIconController.cs` | 托盘提示拼装（`ComposeTooltip`：内容 → `TrayTooltipText.Compose`；无内容时写占位「ScreenMate」） |
| 插件 | `plugins/token-usage/manifest.json` | `showInTray` 开关（1.1.0 引入 / 1.2.0 改文案为「用量浮窗」） |

### 验证（2026-11-29）

- 单测：375 项全过（新增解析 18 项 + 排版 14 项）。
- 真机冒烟（开发构建 + 用户真实 Key）：两家接口 200，日志输出的提示文字与真实用量一致，
  100% 预警、用量条、Credits 短格式均正确；`NotifyIcon.Text` 写入成功（超限会抛异常并被记日志）。
- 多行与字符渲染：spike 实测 tooltip 公共控件（见上）；**最终以用户悬停托盘目检为准**。
- 发版（2026-11-29）：**v1.5.0 已发布**（Release 四件套已上传），本机经**更新器增量升级实测**
  （1.4.0 → 1.5.0，delta 300KB，`Successfully applied 1 delta patches`）；
  v3 排版（用量 + 重置时间同排）经用户悬停目检确认通过。

---

## v2.0.0（2026-12-19）：7 家国内厂商 + 额度配速盘（视觉已被 v2.1.0 取代）

> 范围：`plugins/token-usage/` 重写（manifest 1.x → 2.0.0）、`docs/design/42` 新增可选
> `authHeader` / `authPrefix`、宿主 `TokenUsageParser` / `UsageSectionMapper` / `TokenUsageTrayService`
> 对齐（宿主托盘与插件共用同一套解析语义，fixtures + 契约测试双跑）。

### 支持的厂商（7 家，设置里全部可选，不再让用户填「区域」）

| 顺序 | id | 显示名 | 鉴权 | 端点与要点 |
|---|---|---|---|---|
| 1 | `minimax` | MiniMax | `Authorization: Bearer` | 官方端点组自动回退（国内 / 国际）；解析 5h 窗口与周窗口；有 `start_at/end_at` 时算时间进度 |
| 2 | `mimo` | 小米 MiMo | `Authorization: Bearer` | Token Plan；周期有显式起止（`period.start_at/end_at`）→ 真实时间进度 |
| 3 | `glm` | 智谱 GLM | `Authorization: <key>`（**无 `Bearer ` 前缀**） | manifest 中 `authHeader: "Authorization"`、`authPrefix: ""`；解析 `TIME_LIMIT`（月窗口）与 token 用量 |
| 4 | `kimicode` | Kimi Code | `Authorization: Bearer` | 支持新接口与旧接口（legacy）两种响应；有窗口重置时间时算时间进度 |
| 5 | `stepfun` | 阶跃星辰 | `Authorization: Bearer` | Credits 余额（`剩 983M / 1.6B Credits`）；余额不等于周期额度 → 不冒充时间进度 |
| 6 | `deepseek` | DeepSeek | `Authorization: Bearer` | 余额（CNY / USD）；同上 |
| 7 | `kimi` | Kimi | `Authorization: Bearer` | 开放平台余额（国内 CNY / 国际 USD）；同上 |

- **设置简化**：删掉 `minimaxRegion` / `mimoRegion` 两个下拉（普通用户不该关心区域）；
  插件与宿主托盘服务改为**端点组回退**：同组域名依次尝试，遇到鉴权失败 / 404 / 网络错误换下一地区组。
- **`authHeader` / `authPrefix`（规范 42 §2.3）**：密钥声明新增两个可选字段（默认
  `Authorization` / `Bearer `，前缀可空串），只影响宿主往请求头里怎么拼；
  `hosts` / `urlPrefixes` 白名单、频率上限、DPAPI 存储全部不变。先把规范改到 42，再改解析器 / 门禁 / 内置插件。
  内置插件随宿主发版（不单独分发）；旧宿主不认识新字段，因此 v2 只随支持该字段的新宿主发布。
  `net.fetchSecret` 不再从插件参数读 `authHeader` / `authPrefix`（防请求头注入），宿主一律按 manifest 声明注入
  （`PluginSecretPolicy.BuildAuthHeader`，设置页测试连接 / 托盘 / 桥三处共用；单测覆盖默认 Bearer、空前缀与自定义头）。
- **旧配置兼容**：删掉的 `minimaxRegion` / `mimoRegion` 不再读取，用户设置里残留的旧键会被忽略（不报错、不影响端点选择）。
- 设置页只有 `showInTray`（托盘显示）与 `refreshMinutes`（刷新间隔）两项，都有行说明；
  未配置任何 Key 时卡片给出引导（去设置 → 插件 → Token 用量）。

### 视觉：额度配速盘（不再只是进度条）

- 每家厂商的每个额度窗口画成一个 **SVG 双弧配速盘**：
  - 内粗弧 = 用量（`usage`），外细弧 = 时间进度（只在能从 `resetAt − durationMs` 或显式起止算出来时画）；
  - 指针 / 圆点 + 中心大数字 = **剩余百分比**（`还剩 62%`），一眼看出「时间过了多少、额度还剩多少」；
  - 按 `paceFor()` 给出配速结论：告急 / 新周期 / 偏快（含见底时间估计）/ 从容 / 平稳；
  - 没有重置时间的数据（余额 / 到期 / 未知周期）不编造时间进度，只显示已用量或余额。
- 余额类厂商用**余额卡**（硬币图标 + 金额 + 明细行），显示剩余金额而不是假进度条。
- 错误态用错误卡（Key 无效 / 区域不匹配 / 网络失败），缓存 `cache.v2.<provider>` 过期保留旧数据并标 stale。
- CSS 全部走 token / `color-mix`；品牌色来自 manifest `theme.providers`（7 家各自的 `accent/accentTo`），
  运行时变量 `--tu-accent` / `--tu-accent-to` / `--tu-tone` / `--sm-accent` 已登记 `tools/check-design.py`。

### 验证

- `tests/frontend/token-usage-contract.test.mjs` 18 项（7 家 fixtures + manifest 主题/密钥/域名桩）；
- `tests/frontend/token-usage-plugin.test.mjs` 13 项（配速盘 / 告急 / 无 reset 不编造 / 余额 / StepFun 到期 /
  GLM 鉴权参数 / 地区回退 / 错误卡 / stale 缓存 / 尺寸 / 未配置引导）；
- `tests/ScreenMate.Tests/TokenUsageContractTests.cs` 18 项（C# 孪生解析器与托盘文案）、
  `PluginStandardTests.cs` 新增 `authHeader` / `authPrefix` 默认值与非法值校验；
- 新增 fixtures：`glm-*`、`kimi-code-*`、`stepfun-*`、`deepseek-balance`、`kimi-balance-*`（10 个）。
- **剩余观察**：真实 Key 未接入实测（全部用真实响应形状的 fixture 回归）；真副屏目检配速盘中心文字与
  窄卡（<220px）排版；GLM 非 Bearer 鉴权由解析器单测与实际 Key 再验一次。

## v2.1.0（2026-12-19）：配额账本视觉重做（配速盘 → 配速条）

> 用户反馈 v2.0.0 的配速盘 + 嵌套厂商卡「歪瓜劣枣、混乱、对不齐、看不清、没创意」。重做只动视觉与
> 信息层级，**数据解析 / 密钥 / 桥契约 / 设置项一律不变**（manifest 2.0.0 → 2.1.0）。

### 设计语法（与 sysmon v2.1 的「遥测车道」同一套）

- **卡片玻璃层是唯一容器**：厂商之间只用发丝线 `--stroke-alpha` 分隔；不再每家一张带 accent 径向
  渐变底色的卡；品牌色只用于**身份色点**（`.tu-mark`，8px 圆点）和**用量条填充**。
- **厂商头**：品牌色点 + 名称（14px semibold）+ 套餐标签（纯文字 12px 弱化，全大写 + 字距）… 右侧
  聚合状态（纯文字 + tone 色，**不再是彩色描边 chip**；旧「带白点的彩色方块」标记删除）。
- **每个额度窗口固定层次**：
  1. **头部**：窗口名（`5h` / `周` / `月`，左）+ 「剩余」小字 + **大号剩余百分比**（28/36 semibold、
     `tabular-nums`、右对齐；剩余 ≤10% 时窗口名旁标「将尽」）；
  2. **配速条**（核心创意）：一条 0–100% 胶囊轨——实心填充 = 已用（品牌色渐变）；0 → 时间进度的
     **预期区间幽灵段**（低对比），**白色竖线** = 时间进度位置（只在能算出 elapsed 时出现）。
     用量跑在时间前面，实心段就盖过竖线；跑在后面，幽灵段露在实心段右侧 —— 用几何关系直接表达「快 / 慢」；
  3. **上下文行**：`已用 43% · 时间 30% · 偏快`（节奏判定是 tone 色纯文字，不是 chip）…… 右侧 `3 时 29 分后重置`；
  4. **推算 / 明细行**（12px 三级文字）：`按当前节奏约 1 时 59 分后见底 · 剩 570M Credits`（空间不够时先收这行）。
- **不再有配速盘**：60px 小圆里的双弧 + 指针 + 中心文字在窄卡下挤成一团；线性的配速条在大 / 窄卡上
  都能对齐、也更易读。
- **余额类厂商**（DeepSeek / Kimi / StepFun 等）：只显示大号金额（28px）+ 账户余额说明 + 明细行，
  **不画进度条**、不再画硬币图标，也不给到期时间伪造时间进度。
- **时长文案收紧**：`小时 / 分钟` → `时 / 分`（`3 时 29 分后重置` / `1 时 59 分后见底`），数字列宽更稳定。
- **降级档位**：
  - `@container (max-width: 20em)`（≤280px）：收起推算 / 明细行与页脚；
  - `@container (max-width: 15em)`（≤210px）：只留厂商头 + 窗口名 + 大号读数 + 配速条（隐藏标签 /
    `上次数据` / 上下文行 / 余额明细），主读数降到 20/28；
  - `w < 240`（`is-compact`）：主读数降到 20/28；`h < 190`（`is-short`）：收紧间距并收起标签 /
    明细 / 上下文的一部分。
- **语义保持**：aria-label 仍带完整窗口描述（已用 / 剩余 / 时间进度 / 节奏）；无 reset 时间时**不画**
  幽灵段与竖线、也不给节奏判定；`tu-tone-*` 仍定义语义色（danger / warn / calm / steady / neutral）。

### 回归网

- `tests/frontend/token-usage-plugin.test.mjs` **14 项**：配速条（幽灵段 30% / 标线 30% / 填充 43% / 剩余 57）、
  从容（60/20）、新周期、告急 + 将尽、用尽 100%、无 reset 不画时间进度、余额卡（无配速条）、StepFun 到期、
  GLM 鉴权参数、地区端点回退、错误卡、stale 缓存、尺寸 class（160×120）、未配置引导。
- `tests/frontend/token-usage-contract.test.mjs` 18 项 + C# 契约测试不变（解析未动）。
- 设计门禁 / 插件门禁 / 前端全量（211 项）通过。
- **剩余观察**：真副屏目检（亮壁纸 / 低不透明度下的发丝线、幽灵段与白色标线对比度；7 家全配置时的滚动节奏）。

## v2.2.0（2026-12-19）：设置页密钥管理重做（只列在用的厂商）

> 用户反馈：设置页把 7 家厂商的密钥全列出来，没用到的也占一屏，两列卡片还错位、信息混乱、风格不搭。

- **只列在用的密钥**：已配置的 ∪ 本次从下拉框添加的（按 manifest 顺序）；规则在 `PluginSecretPanelState`
  （纯逻辑有单测），`PluginPage` 只做控件胶水。单密钥插件始终显示那一条、不出下拉框。
- **添加**：`SettingRow`「添加密钥」+ `ComboBox`（占位项「选择要添加的密钥…」，列出还没添加的；选后立即出现横条并聚焦输入框）。
- **横条**：名称 + 状态（已配置 · MM-dd HH:mm / 未配置）+ Key 输入（`PasswordBox` 260 + 「显示」）
  + 说明 caption + 控制台链接（`LinkButtonStyle`）+ 「测试连接」+ 「清除 / 移除」。
  未配置的临时行按钮叫「移除」（只收起，不调存储层）；已配置的叫「清除」（删除成功才从列表消失，失败保留该行并报错）。
  操作反馈只在该条的提示行出现（有内容才显示）。
- **manifest `secrets[]` 新增可选 `description`**（规范 42 §2.3）：`label` 缩短成名称（如「MiniMax 订阅 Key」），
  原括号里的说明搬进 `description`；解析器 / 门禁 `check-plugins.py` / 内置 manifest 三处同步。
- 组件登记：docs/design/40 §七「密钥列表」+ `LinkButtonStyle`（控制台入口这类次要动作的链接按钮）。
- 回归网：`PluginSecretPanelStateTests`（12 项）、`Manifest_SecretDescriptionTooLong_Throws`、
  前端 211 项不变（解析 / 数据契约未动）。

## v2.3.0（2026-12-24）：卡片与托盘统一「时间刻度」（按小时 / 天分档）+ 本机走时钟

> 用户确认的时间口径：5h 窗口以**1 小时**为一档、周窗口以**1 天**为一档，看「已用到哪一档」就能判断
> 用量是不是超前了这一小时 / 这一天的份额。托盘 v1.30.3 已按这个口径量化（`UsageSectionMapper.ElapsedPercent`），
> 这次把**副屏卡片对齐同一条规则**，并修掉几处不合理。

### 统一口径：时间刻度（JS 孪生 `computeStep` ↔ C# `UsageSectionMapper.ElapsedPercent`）

- ≤ 24h 的窗口按**小时**、> 24h 的按**天**；「已进入第 k 小时 / 天」→ **该档档末时间 / 周期总时长**（向上取整）：
  5h / 7d / 30d 这些整档时长就是 `k / N`；**非整档时长按真实边界算**——
  `档末 = min(k × 单位时长, 总时长)`（90 分钟窗口第 1 档末 = 1h/90min = 66.7%；25h 窗口按天分 2 档，
  第 1 档末 = 24h/25h = 96%，不会像 `k ÷ round(时长÷单位)` 那样一开始就 100%）。
  不足 1 档的窗口仍用连续比例；不知道周期时长（余额 / 到期 / GLM 月限额）一律不画、不编造。
- **档 = 这一小时 / 这一天的累计预算**（第 1 小时 = 20%）：标线落在**当前档的档末**，
  已用没超过标线 = 还在本档预算内；超过 = 连这一档的份额一起用掉了。
- 卡片：「已用 43% · **第 2/5 小时** · 偏快」（周窗口是「第 3/7 天」）；配速条上画出**档位刻度线**
  （`.tu-tick`，5h 4 条 / 周 6 条，位置同样按 `min(k × 单位, 总时长) / 总时长`），
  幽灵段与标线落在当前档末——标线每过一小时/天跳一格，与托盘 `|` 同一语义。
  不足 1 档 / 未开始 / 已结束仍写「时间 XX%」。aria-label 仍带时间百分比并补上档位。
- **两个指标分开算（旧版把「档位比例」当时间外推，档刚开始时会系统性低估速度）**：
  1. **预算状态**（语气标签）：已用 vs 当前档预算 —— `已用 > 档预算` → 偏快（明细写「超出本档 3%」；
     2026-12-27 用户要求删掉了前面的「本档预算 40%」，与读数 / 第 k/N 小时重复）：
     没超则按 `已用 ÷ 档预算` < 0.6 → 从容、否则平稳。这也是用户问「这一小时是否超了」的直接答案。
  2. **趋势外推**（明细）：用**连续时间比例** `linear`（真实已过 %）线性外推 —
     `到期约用 = 已用 ÷ linear`；> 100% 时给「按当前节奏约 T 后见底」。
     **只在 `linear ≥ 10%` 后才算**，否则周期刚开始随手用一点就会被外推成几百 %、误报偏快/见底
     （旧版 elapsed ≤ 0.5% 的护栏挡不住「5h 窗口开始 3 分钟用了 2%」）；样本不足时明细为空。
  没超本档预算但趋势已提前用尽（刚进新档时可能）也判偏快，明细只写见底时间。
- **「新周期」的判据从「elapsed ≤ 0.5%」改为「已用 ≤ 0.5%」**（量化后 elapsed 最小就是 20%，旧判据永远不成立）：
  没用过 → 「新周期 · 还没开始用，额度还是满的」。

### 托盘：把档位预算写成文字（12 格条量不出精确位置）

> **2026-12-27 已删除**：用户反馈行尾的 `档60%` 与百分比列重复、显杂乱多余 → `UsageSectionMapper.Build`
> 的时间刻度行只留 `Detail`（无则空），不再写 `档X%`；时间进度仍由条形里的 `|` 表达。
> 同日卡片里的「本档预算 X%」也删了（只留「超出本档 3%」。

- 12 格条 + `|` 插入位置 `round(档百分比 × 12)` 有半格误差：5h 第 1 小时 20% → 2.4 → 2 格（16.7%），
  已用 18% 时填充已经伸到标线右边 → 看起来像超了而实际没超。
- `UsageSectionMapper.Build`：**有时间刻度的行**在 `Text` 里写 `档{round(档百分比)}%`（例 `档40%`，有 `Detail` 时排前面），
  与百分比列直接对比就能得到正确结论，不再依赖字符条取整；**不写重置文案**（原 v1.30.3 规则不变），
  没时间刻度的行仍写重置/到期文案。托盘行宽度 +6 左右，127 字符预算下多厂商仍按原规则丢尾部行。

### 本机走时钟（卡片 + 托盘都不再等下一个取数周期）

- **卡片**：每 30s 本机 tick 一次（`TIME_TICK_MS`，`ctx.setInterval` 托管、遮挡自动暂停），
  只重算时间相关字段（刻度 / 配速 / 重置倒计时）并比对指纹，变了才重渲染；不发请求。
  以前倒计时「3 时 29 分后重置」与时间标线只在取数时刷新 → 会冻 1~60 分钟。
- **托盘（`TokenUsageTrayService`）**：30s 轮询没到取数时间时，用上次数据按**当前时刻**重排并发布
  （`PublishSnapshot`，内容没变时 `TrayInfoService` 指纹挡掉 UI 刷新）。以前刻度只在取数那一刻算，
  刷新间隔调大（最大 60 分钟）小时刻度会滞后一整格。
- 缓存里的旧数据（取数失败回退）也按当前时刻重排——`at` 是取数时刻，不是显示时刻。

### 回归网

- `tests/frontend/token-usage-plugin.test.mjs` 14 → **18 项**：分档（第 2/5 小时 40% / 第 3/5 小时 60% / 第 3/7 天）、
  档位刻度线条数、刚开窗口不误报、预算边界（19% 不算超 / 21% 算超）、趋势用连续时间外推（33% / 84%）、
  非整档 90 分钟窗口（第 1/2 小时 · 66.7% 档末）、本机走时钟跨档（可拨 Clock，断言不发请求）、新周期（0% 已用）、
  原有告急 / 用尽 / 无 reset / 余额 / 到期 / 鉴权 / 回退 / 错误 / stale / 尺寸 / 未配置引导。
- C# 侧：`UsageSectionMapperTests` 增非整档边界（90 分钟 / 25h）与 `档{预算}%` 文案断言；
  托盘本地重排是 App 胶水，无自动化测试（逻辑只有「重调 Build + Publish」一行，依赖 Core 单测）。
- **剩余观察**：真副屏目检档位刻度线（12 格 / 窄卡 160px 下的可读性）与亮壁纸下的对比度；
  托盘 `档X%` 加入后多厂商（4 行以上）的截断是否仍然可接受。

## v3.0.0（2026-12-24）：视觉精简（去噪）

> 用户反馈：卡片里信息冗余、嘈杂，要精简合并、视觉清爽。**只动渲染层与视觉层级**，
> 数据解析 / 密钥 / 桥契约 / 设置项不变（manifest 2.3.0 → 3.0.0）。

### 保留什么

- 厂商头：品牌色点 + 名称 + 套餐标签（弱）+ 右侧「状态」——**只在需要关注时出现**
  （告急 / 偏快 / 余额不足 / 受限 / 上次数据）；正常态不再显示「从容 / 平稳」文字（配速条的几何关系已经表达）。
- 每个额度窗口只留三行：
  1. 窗口名（`5h` / `周` / `月`）+ 剩余百分比大号读数（保留 `剩余` 小字避免与已用混淆）；
  2. 配速条：轨道 + 幽灵时间段（0→时间刻度）+ 品牌色填充（已用）+ 时间刻度标线。
     **去掉逐档刻度线**（`.tu-tick`）—— 档位由下方文字说明，条上只留时间标线，视觉更干净；
  3. 单行 meta：`第 2/5 小时`（或 `时间 XX%`）左，重置 / 到期倒计时右；
     **偏快 / 告急时**才在行首补一个 tone 色词语（并把它需要行动的信息显示出来：见下）。
- 偏快 / 告急时的可执行信息：`超出本档 3%` 或 `按当前节奏约 1 时 59 分后见底`
  —— 只在偏快 / 告急态显示（正常态的推算收进 `title` 与 `aria-label`，不占视觉空间）。
- 余额类厂商：大号金额 + 说明（同一行）+ 充值 / 赠金 / 现金 / 代金券**合并为一行**弱化明细。
- 页脚：只留 `更新于 HH:MM`（stale 由厂商头「上次数据」表示，不再在页脚重复）。

### 去掉什么

- 可见的「已用 43%」重复读数（剩余大号数字 + 条已表达；`aria-label` 仍带完整已用 / 剩余 / 时间进度 / 节奏，
  `token-usage-contract.test.mjs` 改为断言 aria-label 中的已用百分比 —— 契约要求的是两份实现给出同一套数字）；
- 逐档刻度线 `.tu-tick`；
- 正常态的「从容 / 平稳」节奏 chip 与厂商级聚合状态（健康度）；
- 常驻的推算 / 明细行（改为偏快 / 告急时才出现的告警行）；
- 余额明细的多行右对齐排布（合并一行）。

### 回归网

- `tests/frontend/token-usage-plugin.test.mjs`：按新层级更新（大号剩余 %、无刻度线、正常态无节奏词、
  偏快 / 告急可见告警、无 reset 不画时间进度、余额单行明细、stale 标记、尺寸 class）。
- `tests/frontend/token-usage-contract.test.mjs`：断言窗口标签与 `aria-label` 里的已用百分比。
