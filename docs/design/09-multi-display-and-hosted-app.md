# 09 多副屏选择器 + 宿主应用窗口搬运

> 状态：**部分现行**（2026-12-12）：「多副屏选择器」仍现行；**「宿主应用窗口搬运」已被
> [41-hosted-app-mode.md](41-hosted-app-mode.md) 整体取代**（旧方案的容器置顶 + RaiseTop 抢 z 序
> 导致托管失效 + 托盘无响应，已废弃；本文下方第 3~5 条的托管语义仅作历史记录，不要照着实现）。
> 上游：docs/design/01-v1-architecture.md「宿主第三方应用窗口（真窗口搬运）」与「多副屏支持（副屏选择器）」。

## 结论先行

1. **副屏有身份**：每块显示器带稳定 id（Win32 设备名 `\\.\DISPLAY2`）+ 友好描述（`DISPLAY_DEVICE.DeviceString`）。
   设置里选中的副屏按 id 记忆；该屏拔掉后自动回退到第一块副屏并提示（不报错、不阻断接管）。
2. **选择器是 Core 抽象**：`ISecondaryScreenProvider.Current` 返回当前目标副屏；
   `TakeoverController` 改为依赖它，不再硬编码 `SecondaryScreens[0]`。
3. **宿主应用 = 一个被托管到副屏的第三方窗口**：进程名匹配（可选标题子串）→ 接管时搬到副屏指定区域并置顶 →
   退出接管还原原位置与窗口状态。窗口守卫对它**豁免**（否则每 500ms 被搬回主屏）。
4. **宿主窗口的交互靠既有「过界手势」**：接管时光标裁剪在主屏，长按 Alt 解锁后才可点副屏上的宿主窗口。
5. **v1 不做**：多副屏同时接管（**2026-11-18 用户确认：只做一块外屏，此项不做**）、宿主窗口的输入转发、宿主应用的多实例、拖拽选择区域。

> 产品边界更新（2026-11-18）：本篇标题里的「多副屏选择器」降级为**兼容性能力**——
> 多屏环境里可以选接管哪一块，但**不会同时接管多块**（产品形态就是「主屏 + 一块副屏」）。
> 选屏器保留的理由：用户插错线/插到扩展坞时能手动改指向，拔屏回退逻辑也需要它。

## 显示器身份与选择器

### 数据模型

```csharp
public sealed record DisplayInfo(string Id, string Name, ScreenRect Rect, bool IsPrimary);
```

- `Id`：设备名（`\\.\DISPLAY2`），跨分辨率变化稳定，显示器拔插后会变 → 因此同时保留 `Name` 供人看。
- `Name`：`EnumDisplayDevices` 的 `DeviceString`（如 `DELL U2720Q`），为空时回退 `Id`。
- 模拟屏 id 为 `SIMULATED-1`、`SIMULATED-2`。

### 接口变化

`IDisplayTopology`：

| 成员 | 变化 |
|---|---|
| `ScreenRect Primary` | 不变 |
| `IReadOnlyList<ScreenRect> SecondaryScreens` | → `IReadOnlyList<DisplayInfo> SecondaryScreens` |
| 新增 `IReadOnlyList<DisplayInfo> Screens` | 全部显示器（含主屏） |
| `HasSecondary` / `Refresh` / `Changed` | 不变 |

### 选择器

```csharp
public interface ISecondaryScreenProvider { DisplayInfo? Current { get; } }
```

- 实现 `SecondaryScreenProvider(IDisplayTopology, Func<string?> preferredId)`：
  id 命中 → 用它；未命中/为空 → 第一块副屏；无副屏 → null。
- 设置项 `AppSettings.SecondaryScreenId`（string，空 = 自动）。

### 切换生效

设置保存后若处于接管态：**先退出再进入**（容器重新定位到新副屏，光标裁剪按新主屏重申）。
退出接管期间守卫仍工作，状态机路径与紧急恢复一致。

## 宿主应用窗口搬运

### 配置

```csharp
public sealed class HostedAppSettings {
    public bool Enabled { get; set; }
    public string ProcessName { get; set; } = "";   // 不含 .exe，大小写不敏感
    public string Title { get; set; } = "";          // 可空：非空则要求标题包含该串
    public HostedAppPlacement Placement { get; set; } = HostedAppPlacement.Full;
}

public enum HostedAppPlacement { Full, LeftHalf, RightHalf, TopHalf, BottomHalf }
```

### 选窗

`HostedAppManager.SelectWindow(windows, spec)`：进程名匹配 → 有标题 → 可见 → 面积最大者胜出。

### 目标矩形

`HostedAppManager.ComputeTarget(screen, placement)`：整屏 / 左右半屏 / 上下半屏（纯函数，可单测）。

### 搬运与还原

- `IHostedWindowService`（App/Interop 实现，Win32）：
  - `EnumerateWindows()`：EnumWindows → 句柄/进程/标题/矩形/可见性
  - `MoveTo(handle, rect, topmost)`：SetWindowPos(HWND_TOPMOST)
  - `Restore(handle)`：用 `GetWindowPlacement` 记录的原状态还原（含最大化/显示状态）
- `HostedAppManager`（ScreenMate.Content，无 UI 依赖，可单测）：
  - `Attach(spec, screen)`：选窗 → 记录原状态 → 搬运置顶
  - `Detach()`：还原
  - `IsExempt(handle)`：给 `WindowGuard` 用（豁免托管窗口）

### z 序

容器窗口与宿主窗口都是 topmost。顺序：容器先上屏 → 宿主窗口再置顶（SetWindowPos 在后者）。
容器重定位（息屏恢复/拓扑变化）后需重新提一次宿主窗口的 z 序，否则会被容器盖住。

## 守卫豁免

`WindowGuard` 构造函数增加可选谓词 `Func<WindowInfo, bool>? exempt`：
命中则不搬移。App 传入 `win => _hostedManager.IsExempt(win.Handle)`。

## dev-sim 扩展

`SimulatedDisplayTopology.SetSimulation(enabled, screenCount = 1)`：可模拟 N 块副屏，横向排在主屏右侧。
模拟屏 id `SIMULATED-n`。CLI `--dev-sim [n]`：不带数字 = 1 块。

## 验证

- 单测：选择器回退逻辑、选窗优先级、目标矩形计算、守卫豁免、模拟多屏拓扑。
- 手工（dev-sim）：设置里选第二块模拟屏 → 接管 → 容器落在它上面；捕获前台窗口 → 接管后窗口上副屏；退出接管后窗口回到原位。
- 真机（等副屏接上）：多块真副屏选择 + 宿主窗口搬运/还原回归。

## 风险

| 风险 | 处置 |
|---|---|
| 第三方窗口不配合去边框/全屏 | v1 不改窗口样式，只移动 + 置顶 + 缩放 |
| 托管窗口被守卫搬回 | 守卫豁免（句柄级） |
| 退出接管忘记还原 | `Detach()` 在所有非接管态都调用（状态变化 + 进程退出兜底） |
| 选中的副屏被拔 | 选择器回退 + 托盘提示 |
