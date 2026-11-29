# 22 拓扑变化统一处理：热插拔自动接管 + 残留修复 + 主屏切换迁移

> 结论先行（2026-11-29，随 v1.6.0 落地）：
> 1. **插拔外接屏的自动启停**：已支持「记忆态 + 可选强制」——拔掉前是接管态 → 插回（或开机）自动接管；
>    手动退出/紧急恢复过 → 保持正常模式；设置开关「插上副屏总是自动接管」可强制覆盖。
> 2. **拔屏残留仪表盘的 bug 已修**：根因是「撤容器依赖状态机事件成功」——事件被拒就什么都不清，
>    而拔屏瞬间 Windows 会把副屏上的容器搬到主屏。修复 = 「副屏消失 → 无条件清理」。
> 3. **主屏切换无缝迁移**：接管中系统换主屏 → 自动迁移到「新主屏 + 新副屏」（容器重定位、光标重裁、接缝重算），全程不退出接管；迁移失败回退干净退出。
> 4. **目标 1（拼接方向/位置）审计结论**：几何层设计上已全方向覆盖（四边 + 斜角 + 部分相邻分段 + 墨迹外扩），
>    无方向硬编码；本轮补齐位置矩阵单测与真机摆位清单（见 §5）。

## 1. 统一入口：拓扑对账（ReconcileTopologyAsync）

以前的结构是「`WM_DISPLAYCHANGE` → 刷拓扑 → 只看有没有副屏」两个 if，丢信息、有兜底缺口。
重构为单一入口，**所有**拓扑相关事件都对账一次：

```
WM_DISPLAYCHANGE / 电源恢复 / 启动 / 模拟插拔
   → topology.Refresh()
   → App 抓快照（TopologySnapshot.Capture：主屏 + 全部屏 + 接管目标）
   → TakeoverController.ReconcileTopologyAsync(before, after)
        → TopologyChangePlanner.Plan(...)（Core 纯逻辑，决策矩阵见下表）
        → 执行：无条件清理 / 无缝迁移 / 自动接管 / 降级收场
```

决策矩阵（`TopologyChangePlanner`，全部有单测）：

| 变化 | 接管中 | 降级态 | 正常模式 |
|---|---|---|---|
| 副屏拔掉 | 无条件清理 → 降级（意图保持） | 无条件清理（兜底） | 无条件清理（兜底） |
| 副屏插上（含启动即插着） | —（不存在此态） | 按意图恢复 / 收场回正常 | 意图或强制开关开 → 自动接管 |
| 主屏切换 / 副屏矩形或 DPI 变 | 无缝迁移（Reconfigure） | 同「插上」 | 无需动作（下次接管用新拓扑） |
| 拓扑抖动（无实际变化） | 不动 | 不动 | 不动 |

- **去抖**：丢失 → 立即处理（残留要抢在 Windows 搬窗之前）；其它变化 → 400ms 合并（dock 插拔连发多次事件）。
- 「出现」才自动接管，正常模式下的分辨率变化**不会**把用户拽进接管。

## 2. 拔屏残留修复（bug，用户实报：「屏幕会残留着本该在外屏上显示的内容」）

根因链：

1. 拔屏瞬间 Windows 把副屏上的全屏容器**搬到主屏**（系统行为，拦不住）；
2. 旧清理路径 `HandleDisplayLostAsync` 先 `TryFire(DisplayLost)`，**事件被状态机拒绝就直接 return，什么都不清**；
3. 隐藏若再失败一次，仪表盘就常驻主屏。

修复（`TakeoverController.HandleDisplayLostAsync` 重写）：

- **副屏消失 = 无条件清理**：SafeExitAsync（撤容器、解除裁剪、还原托管窗口、停守卫/看门狗）永远执行，
  状态机归位只是收尾；重复拔屏事件也幂等；
- 收到事件**立即同步**处理（不进 400ms 去抖），压缩 Windows 搬窗的可见窗口期；
- 托盘提示「副屏已断开，接管已退出。插回后按设置自动恢复。」

## 3. 自动接管语义（2026-11-29 用户确认：「记忆态 + 可选强制」）

- **记忆意图** `settings.json.LastTakeoverIntent`（跨重启持久化）：
  进入接管（手动/自动/恢复）记 true；托盘切换退出、紧急恢复记 false；**被动拔屏保持原值**。
  → 「拔掉前是接管态 → 插回自动接管；手动退出过 → 插回不接管；开机插着屏且上次是接管态 → 开机自动接管」。
- **强制开关** `settings.json.AutoTakeoverOnConnect`（设置页「副屏 → 插拔副屏时的行为」，默认关）：
  开了则插上副屏总是接管，覆盖记忆意图。
- 策略封装在 `TakeoverAutoPolicy`（Core，读写回调注入，可单测）。

## 4. 主屏切换无缝迁移

- 触发：接管中拓扑快照变化（换主屏、换副屏、改分辨率、换 DPI）。
- 动作：`IDisplayEngine.ReconfigureAsync(context)`——容器挪到新副屏 + 光标裁到新主屏 + 接缝带/墨迹重算。
  新副屏 = 副屏选择器 `Current`（记忆 id 还是副屏就用它，否则非主屏第一块；
  单外屏场景下就是「另一块」——原主屏）。记忆 id 不改写（那块屏变回副屏时仍优先）。
- **不变式**：迁移不重置接缝裁剪的原始光标快照（此刻系统光标槽位里可能正画着裁剪变体，
  重拍快照会把变体当原始图存下来）。`CursorSlotSwapper.Prepare` 幂等（快照只拍一次、看门狗只拉一次），只更新 DPI 换算基准。
- 失败 → 干净退出 + 托盘提示，不裸奔。

## 5. 目标 1 审计：拼接方向 / 位置的覆盖

审计结论（逐子系统复核）：

| 子系统 | 方向无关性 | 说明 |
|---|---|---|
| 光标位置层（ClipCursor + 越界拉回） | ✅ | 裁剪矩形 = 矩形运算，clamp 方向无关 |
| 光标图像层（碎片）：保守内缩 | ✅ | `CursorBoundary.ComputeSpillRects` 四边溢出矩形求交；斜角相接（只碰一个点）两算 |
| 光标图像层：智能（接缝裁剪） | ✅ | `SeamCursorZones.Compute` 四边 + 分段 + 墨迹外扩；双接缝（斜角）各成一带 |
| 分段处理（角落段可达） | ✅ | 只在「墨迹真能碰到副屏」的带内内缩/接管 |
| 窗口守卫 | ✅ | 面积过半判定 + clamp，无方向硬编码 |
| 容器定位 / 宿主窗口搬运 | ✅ | 全部用副屏矩形 / 容器 SurfaceRect |
| 过界手势 / 布局编辑 | ✅ | 无方向语义 |
| dev-sim | 本轮补齐 | 新增 `--dev-sim-side right|left|top|bottom|topright|topleft|bottomright|bottomleft`（含四角斜接） |

单测矩阵（新增 `CursorPositionMatrixTests` + 既有 `CursorBoundaryTests` / `SeamCursorZoneTests`）：
上/下/左/右接缝、斜角相接双边、部分相邻分段、间隙不相邻、超宽副屏钳制、墨迹横向外扩。
真机摆位清单（左/上/下/斜角逐个跑）见 `docs/research/05-real-screen-regression.md` §5，待用户有空时执行。

## 6. 顺带修掉的两个存量 bug（对抗式自审发现）

1. **`ToggleAsync` 在降级态误走 `EnterAsync`**：`IsActive` 在降级态为 false，
   于是 `TryFire(UserToggle)` 把状态机打成 Normal 却继续上屏 → 状态与现实脱节。
   修复：按状态机路由（非 Normal 一律走 `ExitAsync`）。
2. **`EnterAsync` 可重复进入**：已 Active 时再进（如 `--takeover` 与自动接管同时触发），
   `TryFire(UserToggle)` 会把 Active 打回 Normal 却继续上屏。修复：只允许从 Normal 进入。

## 7. 实现落点与验证

- Core：`Display/TopologySnapshot.cs`、`Display/TopologyChangePlanner.cs`、`Takeover/TakeoverAutoPolicy.cs`、
  `TakeoverController`（Reconcile / 无条件清理 / 迁移）、`IDisplayEngine.ReconfigureAsync`、
  `AppSettings`（`AutoTakeoverOnConnect`、`LastTakeoverIntent`）、`SimulatedDisplayTopology`（摆位）、`CommandLineOptions`（`--dev-sim-side`）
- App：`OnTopologyChanged` 重写（快照 + 去抖 + 对账）、启动对账、托盘提示、设置页开关（副屏页）
- 测试：477 项全绿（新增 42：计划器矩阵、清理兜底、意图语义、无缝迁移、迁移失败回退、摆位矩阵、命令行）
- 真机验证：**2026-11-29 当日全部通过**（拔屏无残留、自动接管记忆态/强制开关/启动语义、主屏切换无缝迁移、
  6 摆位矩阵 + 热插拔链路，见 docs/research/05 §5）
