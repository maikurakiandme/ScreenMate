# 32 — 2026-12-04 全面 review 后的加固（并发 / 重入 / 导航守卫 / 写入口收敛 / 门禁）

> 起因：一次全面 review（代码 + 工程流程）。本文只记**结论与不变式**，
> 每条都配了「怎么保证它不被改回去」（单测 / 门禁 / 脚本）。

## 结论（按风险排序）

| # | 问题 | 后果 | 修法 | 回归网 |
|---|---|---|---|---|
| 1 | `CompatDisplayEngine` 被 4 个线程调、20 来个可变字段零同步 | 布局编辑 / 过界手势解锁期间，16ms 循环按旧状态把光标裁回主屏 | 全入口加 `_gate`；不持锁 await；宿主回调锁外发 | `CompatDisplayEngineConcurrencyTests`（含**跨线程重入死锁**测试） |
| 2 | `TakeoverController` 无重入保护、状态机无过渡态 | 「进入接管」await 上屏期间被拔屏/紧急恢复插进来 → 定时器照起、状态说降级、光标被关在主屏 | 状态迁移串行化（`SemaphoreSlim`）+ 内部 `…CoreAsync` | `TakeoverControllerInterleaveTests`（可控时序，3 个用例） |
| 3 | WebView2 无导航守卫、页面无 CSP，而数据桥不校验来源 | 顶层被导航到外部站点 = 把桥交出去（自报 pluginId 调 `net.fetchSecret` / 读别人设置 / 伪造托盘） | `NavigationStarting` 只放行虚拟主机；`NewWindowRequested` 一律拦；`index.html` 加 CSP | 诊断模式自检输出 `csp` 字段（违规事件记录） |
| 4 | 8 处直接改生效设置 + 落盘，其中两处在后台线程 | 后写覆盖前写（刚保存的定时规则被静默回滚） | 唯一写入口 `SettingsMutator`（改对象与写盘同锁；写盘失败回滚内存） | `SettingsMutatorTests`（并发不丢更新 / 失败回滚） |
| 5 | 插件排序规则在 App 层写了两份、都没测试 | 设置里排的顺序和副屏显示不一致 | 唯一实现 `PluginOrderResolver`（Plugins 层） | `PluginOrderResolverTests` |
| 6 | token-usage 孪生解析器（JS ↔ C#）只有一边有测试 | 副屏显示 43%、托盘显示 50% | 共享 fixture + 期望，两边各一个契约测试 | `TokenUsageContractTests` + `token-usage-contract.test.mjs` |
| 7 | `NativeMethods` 单文件 637 行 / 63 个 DllImport，混着 22 个已作废方案的残留声明 | 没人愿意读；残留声明会被误用 | 按主题拆 partial（Cursor / Display / Gdi / Process / Window）；删掉无人引用的声明 | 编译 + `--gdi-probe`（互操作路径没变） |
| 8 | 组合根 1767 行 | 改一处要通读全文 | 抽出 `TopologyCoordinator` / `SceneScheduleCoordinator` / `LayoutCoordinator` | 架构预算门禁（`check.ps1`） |

## 一、引擎并发（不变式）

`CompatDisplayEngine` 的 public 入口全部在 `_gate` 下执行；**private 方法默认调用方已持锁**。

三条硬规矩（改这个文件必须遵守）：

1. **不许持锁 await**：`ShowAsync` / `HideAsync` 必须在锁外 —— WebView2 初始化那几秒会把 16ms 循环整段卡死。
2. **锁内只调「纯 sink」与自带锁的 Win32 封装**：`_log` / `_clipper` / `_cursorMetrics` / `_seamClipper` / `_rawPosition`。
3. **会回调宿主 UI 的必须在锁外发**：`_onTampered` 在宿主那边会 `Dispatcher.Invoke`，
   持锁发 = 「ThreadPool 持锁等 UI、UI 等锁」的死锁。所以篡改上报拆成
   `TakeTamperReport`（锁内判定 + 拼消息）+ `ReportTampered`（锁外发送）。

> 代价：切模式时 `Prepare`（拉看门狗）持锁几十毫秒，16ms 循环这几帧会被推迟 —— 可接受。

## 二、控制器重入（不变式）

- 所有会改状态机 / 启停定时器 / 动引擎的 public 方法先 `await _transition.WaitAsync()`；
- 内部实现拆成 `…CoreAsync`（**不再自己拿锁**：SemaphoreSlim 不可重入）；
- **已持锁的路径里不得再调任何 public 迁移方法**（`ReconcileTopologyAsync` 内部只调 Core 版本）；
- 用 `WaitAsync` 而不是 `Wait`：调用方都在 UI 线程 await，等待期间消息循环照常转。
- 不在闸门里的：`SetInputMode` / `SetLayoutEditMode`（同步、只改标志 + 通知引擎挂起）、
  `ReassertCursorClip` / `ContainCursor`（高频轮询，不能被几秒的迁移堵住）。

## 三、导航守卫与 CSP

- 顶层导航白名单 = 四个虚拟主机（`screenmate.local` / `.user.local` / `.data.local` / `.wall.local`）；
  其余 `Cancel` 并记日志。**iframe 不受影响**（走 `FrameCreated`），所以网页壁纸照常工作。

  > **2026-12-19 更新（R8 隔离后，下面两段的描述已是旧状态）**：
  > `screenmate.user.local` 已删；**网页壁纸 2026-12-12 已删**（壁纸只剩图片 / 文件夹轮播 / 网络壁纸）；
  > 顶层导航只许停在内置 / 数据 / 壁纸主机，**插件 iframe 改由 `PluginFrameHost` 自己的
  > `NavigationStarting` 守卫（只许停在它自己的 `/__sm/frame.html`）**。
  > **导航守卫与写入口收敛这些不变式本身仍现行且必须遵守**，只是上面例举的主机名与壁纸形态过时了；
  > 现行完整描述见 AGENTS「WebView2 顶层导航只许停在虚拟主机上」与 R8 隔离条目。
- `NewWindowRequested` 一律 `Handled = true`（副屏上凭空弹浏览器窗口不是用户想要的行为）。
- `index.html` 的 CSP：`script-src` 只放两个插件主机（远程脚本注入直接失效）；
  `style-src` 必须带 `'unsafe-inline'`（token-usage 用 innerHTML 拼 `style="width:…"`）；
  `frame-src *`（网页壁纸是任意站点的沙箱 iframe）；`connect-src` 只放虚拟主机
  （插件的远程请求全部走宿主桥，不直连）。
  **（R8 后已改：`frame-src` 只留 `https://*.screenmate.local`（通配符只能是最左标签），
  `script-src` 不再要 `blob:`；插件内容各自跑在独立源 iframe 里、自带 CSP。）**
- **出问题怎么查**：诊断模式下页面自检会输出 `csp` 字段（`securitypolicyviolation` 事件记录）。

## 四、设置写入（不变式）

- 生效设置的唯一写入口 = `SettingsMutator`（`Mutate` / `SaveDraft` / `SaveAndCommit` / `Commit`）；
- **禁止**在别处直接改 `_appSettings` 字段或调 `SettingsStore.Save`；
- 改对象与写盘在同一把锁里；写盘失败回滚内存（文件里是什么，生效值就是什么）；
- 已知残留边界：设置窗口的「草稿落盘 → `Commit`」之间还有几毫秒窗口，后台改动可能被草稿覆盖。
  要彻底消掉：让设置窗口也走 `SaveAndCommit`（本轮没动，避免碰设置窗口的保存顺序）。

## 五、门禁与流程（这一轮补的）

| 补的东西 | 为什么 |
|---|---|
| `global.json`（钉死 SDK 10.0.404，`rollForward: disable`） | CI 钉版本、本地靠运气 → 格式门禁会忽红忽绿 |
| `check.ps1` 加 **JS 语法检查**（`node --check` 全仓 js/mjs） | 插件 JS 出错只在 WebView2 里静默失败 |
| `check.ps1` 加 **架构预算**（App 层行数上限） | App 层没有自动化测试，文件越长「改坏没人知道」的面积越大 |
| `check.ps1` 加 `-Strict` / `-Coverage` | 严格模式：缺工具算失败（不许假绿）；覆盖率报表（Core 87% / Plugins 88% / Content 93%） |
| **CI 改成直接调 `tools/check.ps1 -Strict -Coverage`** | 两边已经漂移过一次（CI 缺链接检查）；单一入口不可能再漂移 |
| `.github/dependabot.yml` | 依赖更新靠人想起来；Velopack 排除（与 vpk CLI 版本三处耦合，手工升） |
| `tools/release.ps1` | 发版四步 + 六个坑靠记 → preflight（脏工作区 / 说明在 / 版本没发过 / 远端无 tag / 无实例占用）+ 顺序强制 + `--verify` 校验 untagged；**push 仍然要交互确认** |
| `docs/releases/published-hashes.json` **入库** | delta 基包防护原先在 gitignored 的 `dist/vp/`，清一次就没了 |
| 7 份发版说明从 `dist/` 补进 `docs/releases/` | 它们是唯一副本，违反自己写的「说明要入库」 |
| 回归报告直写 `docs/research/regression-reports/<日期>/` | 以前落在 `.pi/`，忘归档就等于这次回归没记录 |

## 六、这一轮**没有**做的（明确留给以后）

（2026-12-13 更新：前三项已做——组合根又拆了三个 Coordinator（热键/紧急恢复、z 序守护、插件清单/目录），
预算降到 1500；设置窗口保存改走 `SettingsMutator.SaveAndCommit`；`--gdi-probe` 进 CI，判据改两轮增量。）

- **组合根继续拆分**（2026-12-13 同日做掉）：启动编排 → `Coordinators/SingleInstanceCoordinator`，
  命令行自更新 → `Update/UpdateCommandRunner`（+ `VelopackUpdateService.FromOptions`），
  开发模式 → `Coordinators/DevModeCoordinator`，`BuildApplication` 尾部抽成 `RunStartupSequence`；
  顺手把 `DpiAt`（纯逻辑）下沉 Core `DisplayDpiLookup`（带单测）、环境错误弹窗抽成 `Windows/EnvironmentErrorDialog`。
  组合根 1427 → 1184 行，**上限已降到 1200**。
  下一批候选：`BuildApplication` 主体仍是 ~380 行装配（插件栈 / 接管引擎 / 托盘三块），
  拆它们要把字段所有权一起搬，比已拆的几块风险高，单独一轮。
- **dist/vp 的产物**（2026-12-13 决定）：Setup.exe 清掉不留本地（GitHub Release 有原件），
  基包（full.nupkg）40 份全留当 delta 基、留在仓库目录里不搬（用户决定）；体积 6.2GB → 3.0GB。
- **代码签名 / 演示动图**：按 2026-12-03 的决定继续暂缓。
