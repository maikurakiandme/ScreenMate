# 系统监控插件（GPU / 温度 / 风扇）

> 状态：现行 · 2026-12-06 · 对应插件 `plugins/sysmon`（v1.1.0）

## 结论

系统监控插件显示 **CPU / 内存 / 温度 / 风扇 / 每块 GPU**，数据由宿主采样后经数据桥 `system.stats` 交给插件。

**各指标的数据源与可得性**（Windows 上没有单一接口能一次拿全，必须多源拼）：

| 指标 | 数据源 | 可得性 |
|---|---|---|
| CPU 占用 | `GetSystemTimes`（Win32） | 全平台 |
| 内存 | `GlobalMemoryStatusEx`（Win32） | 全平台 |
| 显卡名单 / 显存总量 / LUID | **DXGI 枚举**（`dxgi.dll` P/Invoke） | 全平台，含核显 |
| 显卡占用率 | **PDH** `\GPU Engine(*)\Utilization Percentage` | Win10+，全厂商 |
| 显卡显存占用 | **PDH** `\GPU Adapter Memory(*)\Dedicated/Shared Usage` | Win10+ |
| 显卡温度 / 风扇 / 功耗 | **nvidia-smi**（驱动自带） | **仅 NVIDIA**；其它厂商显示「—」 |
| 机箱风扇转速 | **WMI** `Win32_Fan` | 桌面常见；**笔记本通常不暴露** → 「—」 |
| CPU 温度 | WMI `MSFT_MotherboardTemperature`（桌面）或 PDH 热区（笔记本） | 桌面=真 CPU 温度；笔记本=**机身温度**，来源要标出来 |

**唯一的关联键是 LUID**：Windows 的 GPU 性能计数器实例名只带 LUID
（`pid_1234_luid_0x00000000_0x00014327_phys_0_eng_0_engtype_3D`），不带显卡名字；
DXGI 枚举能给出「名字 ↔ LUID ↔ 显存」→ 两者一拼就知道每块卡的占用率是谁的。

## 架构

```
App/Monitoring/SystemStatsProvider.cs   ← 对外：后台采样 + 缓存快照（数据桥返回它）
App/Monitoring/SystemStatsSampler.cs    ← 组装：快源每次采，慢源 5s 节流
App/Interop/DxgiAdapters.cs             ← DXGI 枚举（名字 / LUID / 显存）
App/Interop/PdhCounterSet.cs            ← PDH 计数器（占用率 / 显存 / 热区温度）
App/Interop/NvidiaSmi.cs                ← nvidia-smi 进程调用
App/Interop/WmiSensors.cs               ← WMI（风扇 / 主板温度）
Core/Monitoring/*                       ← 纯逻辑（聚合、拼装、单位换算），有单测
```

### 硬约束

1. **采样不进 UI 线程**：数据桥 `system.stats` 直接返回**上一轮**的快照，
   采样在 `Task.Run` 里跑（PDH / nvidia-smi / WMI 要几十到几百毫秒）。
2. **按需采样**：快照超过 800ms 才触发一次后台采样 → 没人调用时零 CPU 开销
   （不是常驻定时器）。
3. **慢源节流 5 秒**：`nvidia-smi`（约 60ms）+ WMI（约 20~100ms）不是每秒都查；
   PDH / DXGI / Win32 很便宜，每次都采。
4. **PDH 的 GPU 引擎计数器要两轮才有值**：第一轮 `PdhCollectQueryData` 后读出来是
   `PDH_CSTATUS_INVALID_DATA` → 第一次采样时占用率显示「—」，第二次才有。
5. **缺数据的两种处理，不一样**：
   - **整项缺失的指标 → 那一段直接不显示**（风扇：设备不暴露就整行消失，GPU 风扇不支持就不出现）；
   - **单个数值缺失 → 显示「—」**（0 与「没测到」是两回事，不能写 0）。
6. **温度必须带来源标签**：笔记本上 `\_TZ.THRM` 报的是**机身温度**（本机实测 72~78 °C），
   不是 CPU 封装温度 → UI 上标 `ACPI`；只有桌面主板传感器才标 `CPU`。
7. **温度单位有三套**（PDH 开尔文 / PDH 高精度 0.1 K / WMI 0.1 K）→ 换算集中在
   `Core/Monitoring/ThermalMath.cs`，坏数据（超出 -30..120 °C）直接丢。

### 占用率聚合规则（`Core/Monitoring/GpuEngineAggregator.cs`）

Windows 只给「每进程 × 每引擎」的计数器，聚合规则与任务管理器一致：

- 同一块卡、同一类引擎 → **跨进程相加**；
- 同一块卡、不同类引擎（3D / Copy / Compute / Video）→ **取最大值**（不相加，否则会算出 200%）；
- 结果钳到 0..100。

### 依赖

**唯一新增依赖：`System.Management`（微软官方，Windows-only）** —— 只为 WMI 的
`Win32_Fan`（风扇转速）与 `MSFT_MotherboardTemperature`（真 CPU 温度）。
其余全部是 P/Invoke 或系统自带工具。

## 边界（已接受，不是待办）

- **AMD / Intel 显卡的温度、风扇、功耗拿不到** —— 需要厂商 SDK（ADL / Level Zero），
  不引入。因此这两类卡只显示占用率与显存。
- **笔记本通常没有机箱风扇数据**（本机 `Win32_Fan` 为空）→ **风扇整行不显示**（不是显示「机箱 —」）。
- **笔记本显卡的风扇转速是 N/A**（风扇由整机控制）→ nvidia-smi 返回 `[N/A]` → GPU 行里不出现风扇项。
- **CPU 温度在笔记本上是机身温度** → 标 `ACPI`，不要当 CPU 封装温度看。

## 回归网

- **单测**（`tests/ScreenMate.Tests/Monitoring/`）：LUID 解析、占用率聚合规则、
  温度单位换算与坏数据过滤、nvidia-smi CSV 解析、GPU 读数拼装规则。
- **真机探针**：`ScreenMate.App.exe --sys-stats-probe`
  （在单实例互斥体之前分流，不影响正在运行的实例）→ 日志里打两轮原始快照 JSON，
  用来确认「这台机器上能拿到哪些传感器数据」。

## 插件侧

- 布局：上半「系统」（CPU / 内存 / 风扇），下半每块 GPU 一段（名字 + 厂商色条 + 占用条 +
  温度 / 风扇 / 功耗 + 显存）。GPU 的进度条与百分比列跟上面两行**对齐**。
- **整项缺失的指标自动隐藏**：没有风扇数据 → 系统段的「风扇」行整行消失；GPU 读不到风扇 → 该段不出现。
  （数值型缺失仍显示「—」，不写 0。）
- 设置项：刷新间隔、显示温度、显示风扇、显示显存、显示功耗。
- 插件只负责画，**不自己算**：所有聚合与拼装都在宿主（Core），插件只做「读值 → 填 DOM」。
