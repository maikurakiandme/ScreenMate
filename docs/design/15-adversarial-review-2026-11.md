# 15 — 对抗式代码审查与加固（2026-11）

> 结论先行：本次审查发现 **2 个 P0 安全问题**（`net.fetch` 的 SSRF、插件身份可伪造导致密钥冒用）、
> 3 个 P1（桥调用重复扫盘、诊断脚本常驻开销、设置写入无并发保护）、
> 若干 P2/P3（上帝文件、插件来源重复、无 CI/规范文件、App 层零测试）。
> 本轮先落地「不改用户可见行为、风险低、收益高」的部分；需要动插件加载模型的那条（每插件独立上下文）
> 单独立项，不在本次范围。

## 1. 审查范围与方法

- 范围：`src/`（4 个工程）、`tests/`、`plugins/`、`templates/`、`tools/`、`docs/`。
- 方法：读全部热点文件（`App.xaml.cs`、`DashboardHost.cs`、`PluginLoader/Service/Installer`、
  `TakeoverController`、`NetProxy`、`SecretStore`、`SettingsStore`、`dashboard.js`、`screenmate.js`），
  跑 `dotnet build`（0 警告）与 `dotnet test`（211 通过），按「安全 → 稳定性 → 性能 → 架构 → 工程流程」
  五级排问题。
- 判定标准：安全边界必须由**宿主**强制，不能靠插件自觉；诊断/自检类代码不能进用户默认路径；
  同类逻辑只能有一份实现；能被单测覆盖的纯逻辑必须离开 UI 层。

## 2. 问题清单（含证据与处置）

### P0-1 `net.fetch` 的 SSRF 绕过（可打穿用户内网）

- 证据：`Core/Net/NetProxy.cs` 用默认 `HttpClient`，**自动跟随重定向**（`AllowAutoRedirect` 默认 true）；
  `IsPrivateHost` 只看 **URL 里的主机名**，不解析 DNS。
- 攻击链：插件请求 `http://evil.example/redirect` → 302 到 `http://192.168.1.1/admin` 或
  `http://127.0.0.1:8080/` → 主机名不是内网字面量 → 放行 → 宿主替插件打了内网地址。
  同理 `http://localtest.me/` 这类解析到内网 IP 的域名也会被放行。
- 处置（本次落地）：
  1. 关闭自动重定向，改为宿主手动跟随（≤3 跳），**每一跳重新校验**；
  2. 连接时用 `SocketsHttpHandler.ConnectCallback` 解析 DNS 并校验目标 IP，直接拒绝内网/回环/链路本地地址；
  3. `IsPrivateAddress(IPAddress)` 抽出为独立判定，补齐 `100.64/10`、`198.18/15`、组播等网段。
- 残留：`allowPrivateHosts=true` 时不做内网拦截（仅内部开发用），行为不变。

### P0-2 插件身份可伪造 → 冒用内置插件密钥

- 证据：`App.xaml.cs` 的 `net.fetchSecret` 只校验「调用方自称的 pluginId 对应的插件是不是内置插件」
  与「域名在白名单里」，两者都取自**插件自己传的参数**。
- 攻击链：第三方插件调用 `net.fetchSecret({pluginId:"token-usage", url:"https://www.minimax.cn/..."})`
  → 宿主查 `token-usage` 的描述（内置插件，声明了密钥与白名单域名）→ 注入真实 Key 代发请求。
  插件读不到明文 Key，但可以**用**用户的 Key 消耗额度、拿到账号侧数据。
- 处置（本次落地，结构性修复见 §4）：
  1. 密钥白名单从「域名」收紧为「**URL 前缀**」：`manifest.secrets[].urlPrefixes`（可选字段，
     声明后必须命中；未声明则回退旧的域名白名单，兼容旧插件）；
  2. 每个密钥加**频率上限**（默认 30 次 / 10 分钟），超限直接拒绝，防止刷额度；
  3. 每次带密钥请求都落日志（可审计）。
- 为什么不能只靠这些就「彻底解决」：所有插件脚本跑在**同一个文档上下文**里
  （`dashboard.js` 用 `<script src>` 加载插件），JS 层面无法证明「这段代码属于哪个插件」，
  所以任何纯前端的身份绑定都能被伪造。真正的修复是隔离（§4）。

### P1-1 每次桥调用都重扫磁盘

- 证据：`App.xaml.cs` 的 `ResolvePermissions` / `secrets.list` / `net.fetchSecret`
  每次都 `CreatePluginLoader().LoadAll(PluginSources())` → 枚举目录 + 读每个 `manifest.json`
  + 读每个插件的 `plugin-settings/*.json`。
- 影响：用量插件每 5 分钟轮询一次、todo 每次保存都触发一次全量扫盘；插件多了以后是纯浪费。
- 处置（本次落地）：新增 `Plugins/PluginCatalog.cs` 做**带失效的缓存**
  （插件增删、设置保存、插件设置变更时 `Invalidate()`），桥调用走缓存。

### P1-2 诊断脚本常驻用户路径

- 证据：`DashboardHost.EnsureReadyAsync` 在**每次导航完成**后都执行：页面自检（+800ms）、
  数据桥自检（+600ms）、延迟自检（+2500ms）、视频 FPS 探测（最多 40×500ms ≈ 20s 轮询）。
- 影响：发布版每次刷新仪表盘都要多花数秒、CPU 被 WebView2 占着、日志被自检结果刷屏；
  `AreDevToolsEnabled = true` 在发布版默认开着。
- 处置（本次落地）：诊断能力收进 `--diagnostics`（或环境变量 `SCREENMATE_DIAGNOSTICS=1`）开关，
  默认不执行；DevTools 也只在诊断模式下开启。

### P1-3 设置写入无并发保护

- 证据：`SettingsStore.Save` 是「写 tmp + 覆盖移动」，UI 线程（设置窗口保存）与后台定时器
  （`CheckSchedule` → `Save`）都可能调用；`SecretStore.Set/Delete` 同理。
- 后果：两个线程同时写同一个 `.tmp` → 交错 → 设置文件损坏或丢字段（且 `Load` 只兜 `JsonException`，
  `IOException` 会直接冒到启动流程 → 弹「启动失败」）。
- 处置（本次落地）：`SettingsStore` / `SecretStore` 加锁串行化写入；`Load` 兜住 `IOException`。

### P2-1 `App.xaml.cs` 是 1693 行的上帝文件

- 证据：命令行解析（散落 8 处 `args.Any(...)`）、桥方法注册（~250 行）、设置生效、
  场景调度、宿主应用搬运、退出清理全在一个类里；纯逻辑（参数解析、布局解析）无法单测。
- 处置（本次落地）：
  - 新增 `Core/Startup/CommandLineOptions.cs`：命令行解析抽成纯函数 + 单测；
  - 新增 `App/Hosting/PluginBridge.cs`：桥方法注册从 `App` 抽出，依赖显式注入；
  - 新增 `Core/Bridge/BridgeParameters.cs`：桥参数读取/布局解析抽成可测的纯函数；
  - `App.xaml.cs` 相应瘦身（仍保留组合根职责）。

### P2-2 插件来源定义重复

- 证据：`App.PluginSources()` 与 `DashboardHost.EnsureReadyAsync` 内联的来源列表各写一份，
  且后者没带 `IsBuiltIn` 标记（当前恰好没被序列化，暂未暴露问题，但是定时炸弹）。
- 处置（本次落地）：来源只由 `App` 提供，DashboardHost 改为接收来源委托。

### P3-1 工程基建缺口

- 证据：无 `.github/`（没有 CI）、无 `.editorconfig`、无 `Directory.Build.props`；
  测试只覆盖 `Core/Content/Plugins`，App 层（组合根、桥、设置页）零测试。
- 处置（本次落地）：
  - 加 `.editorconfig`（C# 基础风格与易错规则）、`Directory.Build.props`（统一 `Nullable`、
    `ImplicitUsings`、`LangVersion`、分析器设置，避免 6 个 csproj 各写一遍）；
  - 加 GitHub Actions CI（windows-latest：restore → build → test），提交即验证；
  - 补单测：`CommandLineOptions`、桥参数/布局解析、`NetProxy` 重定向与内网拦截、
    `SettingsStore` 并发与损坏文件、`PluginCatalog` 缓存失效、`SecretUsageLimiter` 限流。

### P3-2 异常与生命周期

- 证据：`App.xaml.cs` 里 `_ = Task.Run(async () => …)`（换副屏重接管）、
  `_ = controller.HandleDisplayLostAsync()` 等**未观察的异步任务**，异常会被静默吞掉；
  退出时 `PrepareForExit` 没有释放 WebView2（`DashboardHost` / 容器窗口）。
- 处置（本次落地）：后台任务统一包一层「记日志」的调度器；`DashboardHost` 实现 `IDisposable`，
  退出时释放 WebView2。

## 3. 本轮落地清单（已实施）

| 编号 | 问题 | 落地内容 | 主要文件 |
| --- | --- | --- | --- |
| P0-1 | `net.fetch` SSRF | 关闭自动重定向 → 宿主手动跟随（≤3 跳，每跳重校验）；连接时解析 DNS 并校验目标 IP；补齐私网网段判定 | `Core/Net/NetProxy.cs` |
| P0-2 | 密钥冒用 | manifest 新增 `secrets[].urlPrefixes`（URL 前缀白名单）；宿主强制命中 + 频率上限（30 次 / 10 分钟）；每次使用落日志 | `Plugins/PluginManifest.cs`、`Plugins/PluginSecretPolicy.cs`、`Core/Secrets/SecretUsageLimiter.cs`、`App/Hosting/PluginBridge.cs` |
| P1-1 | 桥调用重复扫盘 | 新增 `PluginCatalog`（带失效的缓存），插件变更/设置变更时 `Invalidate()` | `Plugins/PluginCatalog.cs` |
| P1-2 | 诊断常驻用户路径 | 自检 / 帧率探测 / DevTools 收进 `--diagnostics`（或 `SCREENMATE_DIAGNOSTICS=1`） | `App/Hosting/DashboardHost.cs` |
| P1-3 | 设置写入并发 | `SettingsStore` / `SecretStore` 内部加锁；`Load` 兼顶 `IOException`；设置窗口改用同一个 Store 实例 | `Core/Settings/SettingsStore.cs`、`Core/Secrets/SecretStore.cs` |
| P2-1 | 上帝文件 | 命令行解析、桥参数解析、桥方法注册三块搬出；`App.xaml.cs` 1693 → 1399 行 | `Core/Startup/CommandLineOptions.cs`、`Core/Bridge/BridgeParameters.cs`、`App/Hosting/PluginBridge.cs` |
| P2-2 | 插件来源重复 | 来源只由 `App` 提供，`DashboardHost` 改为接收来源委托（不再内联第二份） | `App/Hosting/DashboardHost.cs` |
| P3-1 | 工程基建 | 新增 `.editorconfig`、`Directory.Build.props`、`.github/workflows/ci.yml`（push/PR 自动 build + test） | 仓库根 |
| P3-2 | 异常与生命周期 | 后台任务统一走 `RunInBackground`（记日志，不静默吞）；退出时释放 WebView2 | `App/App.xaml.cs`、`App/Hosting/DashboardHost.cs` |

### 行为变化（用户可见）

1. **诊断能力默认关闭**：发布版不再每次导航都跑页面自检与视频帧率探测（启动更快、日志更干净）。
   需要排查时用 `--diagnostics` 启动，或设环境变量 `SCREENMATE_DIAGNOSTICS=1`。
2. **DevTools 默认关闭**（同上，只在诊断模式开）。
3. **带密钥的请求受前缀白名单约束**：内置的 token-usage 插件已声明 `urlPrefixes`；
   第三方插件若声明了 `secrets` 但没写 `urlPrefixes`，仍然按原来的域名白名单工作（兼容）。
4. **带密钥请求有频率上限**：30 次 / 10 分钟（正常用量插件 5 分钟一次，用量远低于上限）。
5. **系统代理下 IP 级内网校验会失效**（代理自己解析域名）：主机名判定与代理策略仍然生效。

## 4. 不在本轮范围（需要单独立项）

- **每插件独立上下文**（R8 的结构性修复）：插件现在以 `<script>` 形式跑在仪表盘文档里，
  同源同上下文 → 插件之间能互相读数据、能互相冒用身份。
  - 选项 A：每插件一个 `<iframe>` + 独立虚拟主机 → 宿主用 WebView2 消息来源（`e.Source`）
    绑定真实 pluginId → 成本约为「每插件一个 WebView2」的 1/10，但要改前端加载模型与插件 SDK（v2 兼容问题）。
  - 选项 B：每插件一个 WebView2（隔离最强，成本最高）。
  - 选项 C：维持现状 + 接受「本地插件即信任」的边界，把密钥类能力收窄（本轮已做 P0-2 的收紧）。
  - 结论：**在开放第三方插件市场之前必须做 A 或 B**；本轮只把 C 的口子收到最小。
- **App 层自动化测试**：WPF 页面难以单测，需要先把设置页的读写逻辑下沉到 Core（下一轮做）。

## 5. 落地记录

### 2026-11-28

- **构建**：`dotnet build ScreenMate.slnx`（Debug 与 Release）→ 0 警告 0 错误。
- **测试**：`dotnet test` → 269 通过（本轮前 211，新增 58）：
  - `NetProxySecurityTests`：私网网段判定、重定向到内网被拒、重定向到公网正常跟随、重定向上限；
  - `CommandLineOptionsTests`：全部命令行开关解析（含 `--diagnostics`）；
  - `BridgeParametersTests`：桥参数读取与布局解析的夹取；
  - `SecretUsageLimiterTests` / `PluginSecretPolicyTests`：限流与前缀白名单；
  - `PluginCatalogTests`：缓存命中与失效；
  - `SettingsStoreConcurrencyTests`：并发写不损坏文件、损坏文件回退默认值。
- **未做**：~~真机冒烟~~ → **2026-11-29 已完成**，见下节。
- **未发布**：~~按版本号规则这轮属于修复类改动 → 下次发版应为 **1.3.3**；发版前需先问用户（AGENTS.md「发布边界」）。~~
  → **2026-11-29 已发布 v1.3.3**（见下节）。

### 2026-11-29 真机验证（用户退出托盘实例后执行）

**验证中发现并当场修复的 2 个真 bug**（都是本轮改动引入的，靠真机跑才暴露）：

1. **启动类任务跨线程访问 WPF**：把 `--dev-preview` / `--takeover` 改走后台调度后，
   直接抛「调用线程无法访问此对象，因为另一个线程拥有该对象」。
   根因：`Task.Run` 起的是线程池线程，WPF 对象只能在 UI 线程访问。
   修复：`RunInBackground` 改走 `Dispatcher.InvokeAsync`。
   **连带修掉一个存量 bug**：原 `RestartTakeoverForScreenChange` 用 `Task.Run` 跑「换副屏后重接管」，
   同样会跨线程失败且异常被静默吞掉（换副屏后不生效）。
2. **`--diagnostics` 开关没接线**：命令行参数解析里漏了这个 flag，只读了环境变量
   → 加了 flag 也不生效（自检照跑不跑）。

**连带要改的两处工具链**（诊断能力默认关闭的直接后果）：

- `tools/pack.ps1` 的打包自检：启动命令改为 `--takeover --diagnostics`（否则等不到「仪表盘自检」日志 → 自检判定失败）；
- `tools/regression/real-screen-regression.ps1`：`Start-SmApp` / `Start-SmAppFresh` 统一带 `--diagnostics`
  （脚本断言依赖自检 / 数据桥自检 / 帧率输出）。

**验证结果**：

| 项目 | 结果 |
| --- | --- |
| `dotnet build`（Debug + Release） | 0 警告 0 错误 |
| `dotnet test` | 269 通过 |
| `--dev-preview --diagnostics` 启动 | 插件 7 个加载、仪表盘自检 / 数据桥自检 / 帧率探测均出结果，**无 ERROR** |
| `--takeover`（默认路径） | 接管启用、窗口守卫生效、插件网络请求正常，**无自检噪音**（诊断默认关闭生效） |
| 密钥请求（新增前缀白名单） | token-usage 真实请求 `https://www.minimax.cn/v1/token_plan/remains` → **200**，未误伤 |
| `tools/pack.ps1` | 发布目录 + Velopack 更新包产出正常，**打包自检通过**（接管已启用 + 仪表盘自检出结果） |
| 真机回归 `-Phase basic` | **21/21 PASS**（接管闭环 / 插件渲染 / 图片+视频壁纸 / 裁剪 / 窗口守卫 / 紧急恢复 / 视频 30fps） |
| 真机回归 `-Phase hosted` | **7/7 PASS**（宿主窗口搬运 + 还原 + topmost 还原） |
| 真机回归 `-Phase zorder` | **4/4 PASS**（容器被盖后自动重新置顶） |
| 真机回归 `-Phase interact` | **6/6 PASS**（Alt 解锁交互 / 防误触 / 裁回） |
| `-Phase reset` | 已停应用、还原 settings.json |

### 2026-11-29 发布 v1.3.3

- 版本号：1.3.2 → **1.3.3**（修 bug 类只加第三位，AGENTS.md「版本号规则」）。
- 产物：`ScreenMate-1.3.3-win-x64-Setup.exe` / `-full.nupkg` / `-delta.nupkg` / `releases.win-x64.json`，
  已上传到 https://github.com/maikurakiandme/ScreenMate/releases/tag/v1.3.3 。
- **本机增量升级实测**：已装的 1.3.2 跑 `--update-now` → 发现 1.3.3 → 下载 delta（268KB）→
  `Applying 1 patches to ScreenMate-1.3.2-full.nupkg` → 应用并重启 → 已装版本变为 **1.3.3**。

#### 发版过程中踩到的坑：增量包（delta）的基包被覆盖

**现象**：第一次跑更新器时，Velopack 下载了 delta（180KB）→ 却开始下载 **75MB 的 1.3.3 全量包**
（本机网络很慢，下了 9 分钟才到 22%）→ 增量更新形同虚设。

**根因**：delta 是基于「上一版的 full nupkg」逐字节算出来的。
今早跑打包自检时用了 `pack.ps1`（**没带 `-Version`**），脚本按 csproj 的版本号把 **1.3.2 重打了一遍**，
覆盖了 `dist\vp\ScreenMate-1.3.2-win-x64-full.nupkg`（哈希 `a089824d…`）。
而用户机器上装的那份（= GitHub 上发布的 1.3.2）哈希是 `5f0b896d…` → 基包对不上 → 增量包失效。

**修复**：

1. 把 `dist\vp` 里的 1.3.2 基包换回已发布的那份（本机 Velopack 缓存里就有，哈希一致）；
2. 重新 `pack.ps1 -Version 1.3.3` → 生成的 delta 变为 268KB（基于正确基包）；
3. 删掉 Release 上的旧附件、重新上传；
4. 重跑更新器 → delta 直接应用成功，全程几秒。

**加的护栏**（防止再踩）：

- `tools/pack.ps1` 新增 `dist\vp\published-hashes.json`（版本 → full nupkg 的 SHA256）：
  打包前若目标版本已有发布记录、而本地产物哈希与之不符 → **直接报错**，提示改用新版本号；
  打包成功后自动写入本次版本的哈希。
- AGENTS.md 增一条约束：**不要用已发布过的版本号重跑 `pack.ps1`**（验证打包链路用新版本号或 `-SkipSmoke`）。
- 本次已用 GitHub 上各历史版本的索引把 1.0.0 ~ 1.3.2 的哈希回填进记录文件。

---

## 6. 后续补做：App 层自动化测试（2026-11-29）

§4 里列的「App 层自动化测试」这条债已在本轮还掉（方案见 design/01 的 M16 记录）。

做法不是「给 WPF 写测试」，而是**把可测逻辑搬出 WPF**：

1. AGENTS.md 先立约束：「App 层（WPF）不写可测逻辑」——纯逻辑必须放 Core / Plugins，
   页面只留「读控件 → 调纯逻辑 → 回填控件」的胶水；
2. 搬了 6 处（密钥探测结论翻译 2 处、插件设置值转换 2 处、场景名校验、定时时间解析），
   新增 50 项单测（269 → 319）；
3. 搬的过程中发现 `WallpaperPage` 与 `WallpaperCatalog` 是**两份素材判定实现**，
   已经不一致（UI 漏 3 种扩展名、多 URL 计数错）→ 合并成一份，顺手修掉。

结论：**「App 层零测试」这个根问题不是补测试能解决的，是分层问题**——
只要逻辑写在 `UserControl` 里，测试就进不去。约束写进 AGENTS.md 才是解法。
