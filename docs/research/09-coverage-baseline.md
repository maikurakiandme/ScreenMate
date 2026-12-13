# 09 覆盖率基线与补测优先级（2026-12-13）

> 结论先行：**总行覆盖率 89.9%（Core / Content / Plugins；App 层按设计不测）**，整体健康。
> 真正的盲区集中在 **`NetProxy`（安全边界，63.2%）** 与两处小的纯逻辑/接线（`CursorClipDepth` 57.9%、
> `WindowGuardRunner` 0%）；`ThemeSystemProbe`（读注册表）属于**合理盲区**，不追。
> 产出方式：`tools/check.ps1 -Coverage`（coverlet，报表在 `tests/ScreenMate.Tests/TestResults/**/coverage.cobertura.xml`）。

## 补测优先级（下一轮做，按收益排序）

| # | 文件 | 现状 | 为什么值得补 | 预估 |
|---|---|---|---|---|
| 1 | `Core/Net/NetProxy.cs`（190 行） | 63.2% | **SSRF 边界是安全防线**：禁内网（含 DNS 解析后 IP）、重定向逐跳校验、超时/大小上限。未覆盖的多半是异常与重定向分支——正是最该有回归网的地方 | 中 |
| 2 | `Core/Takeover/CursorClipDepth.cs`（19 行） | 57.9% | 纯数学（接缝裁剪深度计算），几条断言就够，白捡 | 极小 |
| 3 | `Core/Takeover/WindowGuardRunner.cs` + `IPeriodicTimer.cs` | 0% | 文件本身是接线，但 `IPeriodicTimer` 抽出来就是为了可测（注入假定时器 → 验「到点扫描一次并搬移越界窗口」的调度语义）；`WindowGuard` 本体已有 98% | 小 |
| 4 | `Core/Monitoring/SystemSnapshot.cs`（36 行） | 27.8% | 快照记录类型为主，补缺数据 null 语义（「缺数据不写 0」是硬约束）的断言 | 小 |
| 5 | `Plugins/PluginManifest.cs`（182 行） | 79.7% | 解析器的**负路径**（坏 manifest、越界字段）没盖满；与 R8「插件身份不可信」的输入校验有关 | 中 |
| 6 | `Core/Takeover/TakeoverController.cs`（252 行） | 77.8% | 异步编排，现有 77.8% 已覆盖主要状态迁移；剩余多为异常分支，顺手补、不专项 | 随缘 |

## 合理盲区（不追）

- `Core/Themes/ThemeSystemProbe.cs`（31.8%）：读注册表取系统主题/强调色，外部依赖，单测只能 mock 注册表——收益低；
  行为正确性靠真机目检（深浅色跟随 + 强调色截图）。
- `Core/Secrets/SecretProtector.cs`（91.5%）：DPAPI 调用已盖到主路径，剩余是异常分支。
- **App 层（WPF）覆盖率恒为 0 是设计决定**（AGENTS「App 层不写可测逻辑」）：
  补偿手段是把纯逻辑下沉 Core/Plugins 再测，不是给 App 加测试工程。

## 方法备注

- 数字以 coverlet 的 **line rate** 为准；分支覆盖没开（`check.ps1 -Coverage` 只收集行覆盖）。
- 小文件（<15 行）百分比噪声大，本表不列。
- 基线用法：以后补测完成后对着这张表看涨落，不必每次全量分析；
  总覆盖率若跌破 85% 再跑一轮全量排查。
