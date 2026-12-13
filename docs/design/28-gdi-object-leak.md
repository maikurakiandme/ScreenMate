# 28 — GDI 对象泄漏：托盘右键菜单不显示 / 信息区变白板 / 程序崩溃

> 2026-12-02。承接 [27 托盘悬停卡死与崩溃](../archive/27-tray-hover-freeze-and-crash.md)。
> 用户报：**在托盘图标上右键，右键菜单弹不出来；悬浮信息栏变成白板；随后程序崩溃。**

## 结论（先说结论）

**根因不是托盘、不是菜单、也不是 WPF 渲染 —— 是进程的 GDI 对象被泄漏打满了。**

```
GetIconInfo 每次调用都**新建** hbmMask / hbmColor 两张位图（MSDN：调用方负责 DeleteObject）
        ↓ 我们从没删过
光标度量每 200ms 采一次样 → 每次漏 2 个 GDI 对象 ≈ 10 个/秒
        ↓ 约 17 分钟
进程的 10000 个 GDI 对象打满（GetGuiResources == 10000）
        ↓ 所有依赖 GDI 的绘制全部失败
① 托盘右键菜单：ToolStrip.OnPaint → Graphics.FromHdc 抛 ExternalException → 菜单画不出来
② 托盘信息区：WPF HwndTarget 取 DC 失败 → 渲染目标死掉 → 窗口变白板
③ 进程崩：渲染目标恢复也失败（GetDC 返回 NULL）→ 界面彻底死掉
```

修法：**在 `SystemCursorReader.Read` 里把 `GetIconInfo` 给的两张位图 `DeleteObject` 掉**，
再加一个 GDI 对象数看门狗（超阈值告警），让同类事故下次能一眼定位。

## 证据（都是实测，不是猜测）

### ① Windows 事件日志直接点名「GDI 句柄泄漏」

WER 事件 1001，2026-12-02 14:29 / 15:28 / 15:54 / 16:26 各两条：

```
FriendlyEventName=GDIObjectLeak
AppName=ScreenMate.App.exe
AppStamp=65544.0
GDIObjectType=5
```

### ② 泄漏中的进程确实把 GDI 对象打满了

对本机正在跑的实例（pid 3204）用 `GetGuiResources(GR_GDIOBJECTS)` 采样：

```
16:28:33 gdi=10000 user=64     ← 顶到上限（默认 GDIProcessHandleQuota = 10000）
16:28:58 gdi=10000 user=64     ← 稳定在上限（分配全失败，所以不再涨）
```

### ③ 应用日志里的时间线完全对得上

```
15:39:01 启动
15:55:42 INFO 读不到系统光标位图（GetDIBits 读掩码失败（64x64））   ← GDI 开始不够用（启动后 16 分钟）
16:01:51 WARN 接缝裁剪位图失败 → 退回保守模式                        ← 同样症状
16:24:34 ERROR WinForms 线程异常（已拦截，不弹窗）。
        System.Runtime.InteropServices.ExternalException (0x8000FFFF):
        An object could not be created, possibly due to a lack of memory, but most likely due to invalid input.
           at System.Drawing.Graphics.FromHdcInternal(IntPtr hdc)
           at System.Windows.Forms.ToolStrip.OnPaint(PaintEventArgs e)      ← 用户右键 → 菜单画不出来
16:25:53 ERROR UI 线程未处理异常（已拦截，程序继续运行）。
        System.OutOfMemoryException: Insufficient memory to continue the execution of the program.
           at System.Windows.Interop.HwndTarget.UpdateWindowSettings(...)   ← 渲染目标死掉 → 窗口变白板
16:25:53 ERROR 后台任务「渲染目标恢复（重建窗口）」失败。
        System.ComponentModel.Win32Exception (0x80004005): 操作成功完成。
           at MS.Win32.UnsafeNativeMethods.GetDC(HandleRef hWnd)            ← 连恢复都取不到 DC
```

**「启动后 16 分钟开始出现 GDI 失败」这个数字非常关键**：10 个/秒 × 960 秒 ≈ 10000，
正好是上限。所以泄漏的速率可以从时间线反推出来。

### ④ 探针直接定位到漏的那一行（`--gdi-probe`）

在 `ScreenMate.App.exe --gdi-probe` 里逐段跑「可疑热路径」，打印每段前后的 GDI 对象数
（修复前）：

```
[probe] baseline gdi=0 user=2
[probe] SystemCursorReader.ReadCurrent x300:   gdi 0    → 600    （Δ600，每次 2.00）  ← 就是它
[probe] GetDC/ReleaseDC x300:                 gdi 600  → 600   （Δ0）
[probe] GetDC 不释放 x300:                     gdi 600  → 900   （Δ300，每次 1.00）
[probe] GetIconInfo x300:                     gdi 900  → 1500  （Δ600，每次 2.00）  ← 元凶
[probe] TrayIconLocator.TryGetIconRect x40:   gdi 1500 → 1500  （Δ0）
[probe] Win32CursorMetrics.GetMetrics x300:   gdi 1500 → 1504  （Δ4）
[probe] TrayInfoWindow.SetContent x200:        gdi 1504 → 1506  （Δ2）
[probe] WinForms NotifyIcon + 菜单 x20:        gdi 1506 → 1620  （Δ14）
```

`GetIconInfo` 每次调用正好漏 **2 个** GDI 对象（= 它新建的两张位图）。
`Win32CursorMetrics.GetMetrics` 只涨 4 个，是因为它内部有 200ms 的采样节流 + 句柄缓存；
真正每次都调的是 `SystemCursorReader.Read`（光标度量采样路径）。

### ⑤ MSDN 原文（为什么是我们漏了）

`GetIconInfo`（learn.microsoft.com）：

> **GetIconInfo creates bitmaps for the hbmMask and hbmColor members of ICONINFO.
> The calling application must manage these bitmaps and delete them with DeleteObject call
> when they are no longer necessary.**

## 修复

### ① 根因修复（`Interop/SystemCursorReader.cs`）

```csharp
if (!NativeMethods.GetIconInfo(hCursor, out var icon) || icon.hbmMask == IntPtr.Zero) { ... }

try
{
    return ReadBitmaps(icon);       // 原来所有读图逻辑都在这里
}
finally
{
    DeleteIconBitmaps(icon);         // 新增：读完必须删掉 GetIconInfo 新建的两张位图
}
```

`DeleteIconBitmaps` → `TryDelete` → `DeleteObject`（失败不抛：清理失败不该影响读图结果）。
`hbmColor` 可能为空（单色光标）→ 空句柄跳过。

修复后探针：

```
[probe] SystemCursorReader.ReadCurrent x300: gdi 0 → 0（Δ0）
[probe] Win32CursorMetrics.GetMetrics x300: gdi 0 → 0（Δ0）
[probe] CursorSlotSwapper 换图/还原 x30:    gdi 0 → 3（Δ3，可忽略）
[probe] ContextMenuStrip 重建 + 打开 x20:   gdi 0 → 0（Δ0）
```

**顺带确认其它路径都不漏**：接缝裁剪换图/还原（`CreateDIBSection` 有 `DeleteObject`、
`CreateIconIndirect` 交给 `SetSystemCursor` 消费）、托盘菜单重建、托盘信息区内容重建。

### ② 早期预警（`Diagnostics/GdiUsageWatcher.cs` + `Interop/GdiUsage.cs`）

每 30 秒查一次 `GetGuiResources`：

| GDI 对象数 | 动作 |
|---|---|
| ≥ 1000 | 记一行警告（「偏高，持续增长说明有句柄泄漏」） |
| ≥ 5000 | 记警告 + 托盘气泡提示（10 分钟节流） |

**为什么必须有**：GDI 打满后的症状（菜单画不出来、窗口变白板）跟「托盘逻辑写错了」
长得一模一样，日志里只剩几行 GDI 异常，看不出是泄漏。下次同类事故要能一眼定位。

### ③ 诊断工具（`Diagnostics/GdiProbe.cs`，`--gdi-probe`）

逐段跑可疑热路径并打印 GDI 对象增量 —— **任何热路径的增量都应该是 0**。
在单实例互斥体之前分流，不影响正在运行的实例：

判据与容错（2026-12-13 实测定型）：每段跑两轮，**第二轮增量 ≤ 2 判通过**（一次性分配 /
懒缓存只在第一轮出现，卡 Δ=0 会误报）；第二轮不收敛**自动复测一轮再判**（瞬时抖动
能造出 Δ3 的假信号，真泄漏每轮都涨、复测照样不收敛）；段内异常只让该段判 FAIL，
不连坐其它段；GitHub Actions 的无 shell 服务会话里，动全局光标 / shell 资源的段
（光标换图、菜单重建）会**无规律硬崩**（无异常栈、死点会漂移，2026-12-13 三次实测），
CI 自动跳过这两段（防泄漏判据本体——GetIconInfo 热路径——照跑），本地自检照跑。

```
ScreenMate.App.exe --gdi-probe
```

## 教训（写进 AGENTS.md）

1. **凡是把句柄交给你的 Win32 调用，文档说「调用方负责释放」的，一律要释放**。
   本项目里踩过的：`GetIconInfo`（两张位图）。
2. **GDI / USER 对象有每进程上限（默认各 10000）**。做 Win32 互操作时，
   「创建了但没销毁」不会立刻报错，而是**十几分钟后**以「界面画不出来」的形式炸给你看。
3. **「界面突然画不出来 / 变白板 / 崩溃」先查资源计数**（`GetGuiResources`），
   不要一上来就怀疑 UI 逻辑 —— 这次绕了大半天，最后是 WER 的 `GDIObjectLeak` 事件点破的。
4. **新增 Win32 互操作路径后，用 `--gdi-probe` 跑一遍**，确认增量为 0。

## 相关

- [27 托盘悬停卡死与崩溃](../archive/27-tray-hover-freeze-and-crash.md) —— 上一次托盘事故（UIA 全桌面遍历 + WinForms 错误对话框）
- [26 渲染失败恢复](26-render-failure-recovery.md) —— 渲染目标死掉的自愈机制（本次事故里它救回了进程，但恢复本身也因 GDI 耗尽而失败）
- [21 接缝裁剪光标](21-seam-clipped-cursor.md) —— `SystemCursorReader` 的来历（读光标位图是为了裁接缝）
