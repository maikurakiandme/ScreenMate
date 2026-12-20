# 09 覆盖率基线与补测优先级（2026-12-13）

> 结论先行：**总行覆盖率 90.3%（Core / Content / Plugins；App 层按设计不测）**，整体健康。
> （2026-12-21 实测重测：1173 项全过下量得 90.3%。旧记录的 91.2% / 89.9% 都是不同时间点的快照，
> 会随代码与测试增长漂 —— **以 `tools/check.ps1 -Coverage` 的当场输出为准，不要把数字当常量引用**。）
> 二轮补测（2026-12-13 同日）已把前三优先级做掉：`CursorClipDepth` / `WindowGuardRunner` / `IPeriodicTimer` 拉到 100%，
> `SystemSnapshot` 到 75%，`NetProxy` 到 70.5%（残余是真实网络连接路径，见下）。
> 剩余盲区集中在 **`NetProxy` 连接路径** 与 `PluginManifest` 负路径；
> `ThemeSystemProbe`（读注册表）属于**合理盲区**，不追。
> 产出方式：`tools/check.ps1 -Coverage`（coverlet，报表在 `tests/ScreenMate.Tests/TestResults/**/coverage.cobertura.xml`）。

## 补测记录与剩余优先级

| # | 文件 | 基线（2026-12-13） | 现状 | 说明 |
|---|---|---|---|---|
| 1 | `Core/Net/NetProxy.cs`（190 行） | 63.2% | **70.5%** ✅ 部分 | 二轮补齐：超时钳制、303 转 GET、重定向链/相对 Location/无 Location 3xx/带凭据目标、响应上限、字符集回退、异常兜底、头/体透传。**残余是 `CreateHardenedClient` 的 `ConnectCallback`**（真实 DNS 解析 + 建连，单测不碰网络）与个别异常分支 → 见「合理盲区」 |
| 2 | `Core/Takeover/CursorClipDepth.cs`（19 行） | 57.9% | **100%** ✅ | `Get` / `With` / `IsNone` 全覆盖，含非法枚举值分支 |
| 3 | `Core/Takeover/WindowGuardRunner.cs` + `IPeriodicTimer.cs` | 0% | **100% / 100%** ✅ | 构造函数加了 `timerFactory` 注入口（原来写死 `SystemPeriodicTimer`，假定时器注不进去）；测试验「到点扫一次并搬移越界窗口、Start/Stop 透传、异常兑底」；真实定时器有不脆的冒烟（会到点、Stop 后 ≤1 个在途 tick） |
| 4 | `Core/Monitoring/SystemSnapshot.cs`（36 行） | 27.8% | **75%** ✅ | 补「缺数据不写 0」契约（GPU 读数 null 过 JSON 序列化仍是 null）+ `MemoryPercent` 钳制与除零保护；余下是 record 生成成员，不追 |
| 5 | `Plugins/PluginManifest.cs`（182 行） | 79.7% | 79.7% ⬜ | 解析器的**负路径**（坏 manifest、越界字段）没盖满；与 R8「插件身份不可信」的输入校验有关（预估中） |
| 6 | `Core/Takeover/TakeoverController.cs`（252 行） | 77.8% | ~77% ⬜ | 异步编排，现有覆盖已盖主要状态迁移；剩余多为异常分支，顺手补、不专项（随缘） |

## 合理盲区（不追）

- `Core/Themes/ThemeSystemProbe.cs`（31.8%）：读注册表取系统主题/强调色，外部依赖，单测只能 mock 注册表——收益低；
  行为正确性靠真机目检（深浅色跟随 + 强调色截图）。
- `Core/Secrets/SecretProtector.cs`（91.5%）：DPAPI 调用已盖到主路径，剩余是异常分支。
- `NetProxy.CreateHardenedClient` 的 `ConnectCallback`（约 40 行）：真实 DNS 解析 + 建连的路径，
  单测不碰网络 → 靠 `IsAllowedUrl` / `IsPrivateAddress` 的纯判定测试兜语义；
  真实拦截行为（域名解析到内网被拒）在真机冒烟里看日志验证。
- **App 层（WPF）覆盖率恒为 0 是设计决定**（AGENTS「App 层不写可测逻辑」）：
  补偿手段是把纯逻辑下沉 Core/Plugins 再测，不是给 App 加测试工程。

## 方法备注

- 数字以 coverlet 的 **line rate** 为准；分支覆盖没开（`check.ps1 -Coverage` 只收集行覆盖）。
- 小文件（<15 行）百分比噪声大，本表不列。
- 基线用法：以后补测完成后对着这张表看涨落，不必每次全量分析；
  总覆盖率若跌破 85% 再跑一轮全量排查。
