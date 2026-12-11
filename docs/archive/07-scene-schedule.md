# 07 场景定时自动切换

> 状态：**已退役（2026-12-11）** —— 用户决定「定时切换场景没有必要」，功能整体删除：
> 设置页的「定时」页、`SceneSchedule` / `SceneScheduler`（Core）、`SceneScheduleCoordinator`（App）
> 与 `settings.json` 里的 `sceneSchedules` / `lastScheduleTrigger` 字段全部移除。
> 旧 `settings.json` 里的这两个字段被**忽略**（System.Text.Json 默认忽略未知字段），不影响启动。
> 场景本身（手动切换）仍在，入口并进设置页的「显示」页（见 [05 副屏场景](../design/05-dashboard-scenes.md)）。
> 本篇留作决策历史：**为什么当初做了定时切换**（到点自动切 = 场景的天然延伸），以及它的触发语义与轮询实现。

## 结论

- **定时规则 = 时间点 + 星期 + 目标场景**（`SceneSchedule { SceneId, Time, Days, Enabled }`），存 `settings.json` 的 `SceneSchedules`。
  `Days` 为空 = 每天；UI 用周一~周日 7 个勾选框。
- **触发语义（关键决策）**：场景 = 「今天已到点的最新一条启用规则」指定的场景。在**最新已到点规则发生变化时**触发，
  手动切换视为用户意图，**在下一个规则时间点前保持有效**。
  - 到点触发：9:00 规则到点 → 切「工作」；
  - 错过补触发：睡眠/关机错过了 9:00 规则，10:30 恢复 → 补触发（时间表是当前状态的权威）；
  - 手动优先到下个规则点：15:00 手动切「休息」→ 不会被 9:00 规则抢回去，18:00 规则到点才切；
  - 重启保持：触发键持久化在 `LastScheduleTrigger`（日期 + 规则键），重启不重复触发，手动选择可带过重启。
- **轮询而非系统级定时**：20s 一次纯逻辑比对（`SceneScheduler.LatestElapsed`），无新依赖、无注册表、无计划任务。
  切场景的动作（热键重注册等）切回 UI 线程执行（HwndSource 必须在有消息泵的线程创建）。
- **不做（本轮）**：按日期范围/节假日、开机后延迟触发、多套时间表、到点提醒气球以外的通知。

## 数据模型

```csharp
// Core/Settings/SceneSchedule.cs
public sealed class SceneSchedule
{
    string Id;                 // 规则 id（稳定）
    string SceneId;            // 目标场景 id
    TimeSpan Time;             // 触发时间点（HH:mm）
    List<DayOfWeek> Days;      // 生效星期；空 = 每天
    bool Enabled;              // 可临时停用
}
// AppSettings.SceneSchedules : List<SceneSchedule>
// AppSettings.LastScheduleTrigger : string   // 「日期|规则键」，防重复触发（含重启）
```

## 调度语义（SceneScheduler，纯逻辑可单测）

```
LatestElapsed(rules, now)  = 今天（星期匹配）已到点（Time <= now）的启用规则里，时间最晚的那条；没有则 null
KeyOf(rule, now)           = $"{now:yyyy-MM-dd}|{rule.Id}|{rule.Time:hh\\:mm}"

检查循环（20s 一次 + 启动时一次）：
  rule = LatestElapsed(...)；key = rule is null ? "" : KeyOf(rule, now)
  if key == settings.LastScheduleTrigger: 什么都不做
  else: settings.LastScheduleTrigger = key；若 rule.SceneId ≠ 当前场景 → 应用场景（切 UI 线程）

任何用户动作（手动应用场景 / 保存设置）= 用户意图：
  settings.LastScheduleTrigger = 当前 key（快照），写盘
```

## 模块归属

| 关注点 | 位置 |
|---|---|
| 规则模型 + 调度纯逻辑 | `src/ScreenMate.Core/Settings/SceneSchedule.cs`（`SceneScheduler`） |
| 规则列表 / 触发键 | `src/ScreenMate.Core/Settings/AppSettings.cs` |
| 轮询与执行（切 UI 线程） | `src/ScreenMate.App/App.xaml.cs`（`CheckSchedule` + 20s timer） |
| 规则管理界面 | `src/ScreenMate.App/SettingsWindow.xaml(.cs)`（「定时」页签：列表 + 时间/场景/星期/启用 编辑） |

## 验证

- 单测：LatestElapsed（最新已到点、未来规则忽略、停用忽略、星期不匹配忽略、Days 空 = 每天）、KeyOf 稳定。
- 真机：改系统时间造「到点」，或写一条 1 分钟后的规则 → 日志「定时规则触发：→ xx」+ 仪表盘按目标场景重载；
  手动切场景后 20s 内不被抢回。

### 实测通过（2026-11-18，开发预览环境 + 单测 117 项）

1. 写一条 90 秒后（12:12）触发的规则 → 12:12:10 日志「定时规则触发：12:12 → 场景 scene-focus-1」「已切换场景：专注（插件 countdown, clock）」；
2. 触发后 130 秒内无重复触发（触发键 `日期|规则|时间` 防重生效，含重启路径）；
3. 调度纯逻辑单测 7 项：最新已到点选择、未来/停用/星期不匹配忽略、每天语义、准点触发、键稳定性。
