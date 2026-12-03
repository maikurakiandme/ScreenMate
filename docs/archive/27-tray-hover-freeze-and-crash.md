# 27 — 托盘悬停：浮窗不出现 / 系统卡顿 / 崩溃退出

> 📦 **已归档**（2026-12-03，从 `docs/design/` 移入）——本文不是现行方案，不要照着实现。现行替代见 [docs/README.md 的归档清单](README.md)。

> 2026-12-02。承接 [25 托盘信息区](25-tray-info-panel.md)、[26 渲染失败恢复](../design/26-render-failure-recovery.md)。
> 用户报：**鼠标移到系统托盘图标上，原本的浮窗显示信息无法出现，然后整个系统出现卡顿，随后整个软件崩溃退出。**
>
> ⚠️ **本文描述的「自绘浮窗 + UIA 定位」方案已被 [29 托盘信息区回退到系统 tooltip](../design/29-tray-tooltip-fallback.md) 取代**：
> 2026-12-03 起自绘浮窗整套删除（`TrayInfoWindow` / `SystemTheme` / `TrayIconLocator` /
> `TrayHoverDetector`），悬停时不再有任何自绘 UI，也不再做 UIA 定位 ——
> 本文修的两个根因**随代码一起消失**。
> 本文保留：WinForms 异常逃逸的坑（**仍在**，见下）与事故复盘思路。

## 结论（先说结论）

三个症状是**一条因果链**，不是三个独立的 bug：

```
① 托盘图标定位用「全桌面 UIA 子树遍历」，且跑在 UI 线程
        ↓（本机实测：某个第三方窗口的一棵 UIA 子树要 9.2 秒）
② UI 线程被卡住 9~20 秒 → 程序「未响应」、副屏仪表盘不刷新、系统整体发卡；
   悬停计时器根本跑不起来 → 托盘浮窗永远弹不出来（用户症状 1、2）
        ↓（这段时间里用户去点托盘菜单 → 某个回调抛异常）
③ WinForms 的异常处理路径是「弹自己的 ThreadExceptionDialog」，
   而这个对话框的构造函数在本机抛 ArgumentException → 二次异常逃出 WndProc
   → 0xc000041d（STATUS_FATAL_USER_CALLBACK_EXCEPTION）→ 进程直接死（用户症状 3）
```

修法三条，缺一不可：

| # | 修法 | 落在哪 |
|---|------|--------|
| A | **托盘图标只在托盘相关窗口里找**（任务栏 + 溢出区弹层），不再遍历整个桌面；且**放到后台线程**，UI 线程一秒都不等它 | `Tray/TrayIconLocator.cs`、`Tray/TrayIconController.cs` |
| B | **WinForms 永远不弹自己的错误对话框**：改 `CatchException` + 自己接 `ThreadException`；所有托盘回调自己 `try/catch` | `App.xaml.cs`、`Tray/TrayIconController.cs` |
| C | 悬停判定下沉到 Core（可单测）+ 溢出区第一排图标也能触发（旧的固定 340px 启发式漏掉了它） | `Core/Tray/TrayHoverDetector.cs` |

## 根因（都是实测，不是猜测）

### ① 浮窗不出现 + 系统卡顿 —— UI 线程在全桌面跑 UIA

旧实现（`TrayIconLocator.TryGetIconRect`）：

```csharp
var root = AutomationElement.RootElement;
foreach (AutomationElement window in root.FindAll(TreeScope.Children, Condition.TrueCondition))
    foreach (AutomationElement element in window.FindAll(TreeScope.Descendants, nameCondition))
        ...
```

即：**枚举桌面每一个顶层窗口，再把每个窗口的整棵 UIA 子树走一遍**。

UIA 子树的大小完全由**别的程序**决定，不由我们决定。本机 2026-12-02 实测（脚本逐窗口计时，见下）：

| 顶层窗口 | 遍历耗时 | 元素数 |
|---|---:|---:|
| `Shell_TrayWnd`（任务栏） | 31ms | 18 |
| `Shell_SecondaryTrayWnd` | 10ms | 10 |
| `Chrome_WidgetWin_1`（Edge，4 个标签页） | 80ms | 378 |
| **`OrpheusBrowserHost`（某 Electron 应用）** | **9182ms** | 0 |
| 其余 12 个窗口合计 | ~30ms | ~20 |

一次查找 ≈ **9.2 秒**（运气好时 15~50ms）。而这段代码跑在 **UI 线程**上，
且**每 250ms 一次轮询、结果只缓存 2 秒** → 光标一靠近任务栏，UI 线程就被反复卡住 9~20 秒。

后果全部对上用户症状：

- **浮窗不出现**：悬停计时器（DispatcherTimer）在被卡住的 UI 线程上排队，500ms 的判定根本跑不到；
- **系统卡顿**：WPF UI 线程是整个界面（副屏仪表盘、设置窗、托盘菜单）的心跳，被卡住 = 整个程序僵住；
  Windows 还会把这种状态记成「应用程序未响应」（本机 WER 里确实躺着一份 14:29 的 AppHang 全内存转储）；
- 顺带：**这个遍历还会走进我们自己进程的窗口**（仪表盘是 WPF + WebView2），
  UIA provider 需要 UI 线程应答 → **自己等自己**，是最典型的自死锁形态。

实测（修复前，脚本在 UI 线程里逐窗口计时）：

```
[14:58:04.212] probe Xaml_WindowedPopupClass 2ms n=0
[14:58:04.245] probe Shell_TrayWnd 31ms n=0
...
[14:58:04.318] probe Chrome_WidgetWin_1 32ms n=0
[14:58:13.501] probe OrpheusBrowserHost 9182ms n=0     ← 就是它
```

修复后（同样的悬停动作）：**CPU 增量 0.02~0.06 秒/秒**（等于空闲），浮窗 0.8 秒内出现。

### ② 溢出区第一排的图标点不到 —— 固定 340 像素的启发式

旧代码判断「光标是否在托盘附近」是「任务栏矩形向上扩 340 像素」。

实测几何（2880×1800 @200%）：任务栏顶边 y=1704，溢出区弹层顶边 y=1340，
**第一排图标在 y=1350~1430**，离任务栏 274~354 像素 → **第一排的一部分落在 340 之外**。
本机的 ScreenMate 图标恰好就在第一排最左 → 那个位置永远触发不了悬停。

→ 修法：不再猜距离，直接用 Win32 枚举**托盘相关窗口的真实矩形**
（`Shell_TrayWnd` / `Shell_SecondaryTrayWnd` / 溢出区弹层），光标在其中就去找图标。

### ③ 崩溃退出 —— WinForms 的错误对话框把「可恢复异常」变成「致命崩溃」

Windows 事件日志（.NET Runtime 事件 1026，2026-12-02 14:35:46）：

```
The process was terminated due to an unhandled exception.
System.ArgumentException: Win32 handle that was passed to Icon is not valid or is the wrong type.
   at System.Drawing.Icon..ctor(HICON handle, Boolean takeOwnership)
   at System.Drawing.SystemIcons.GetStockIcon(StockIconId stockIcon, Int32 size)
   at System.Windows.Forms.ThreadExceptionDialog..ctor(Exception t)
   at System.Windows.Forms.Application.ThreadContext.OnThreadException(Exception ex)
   at System.Windows.Forms.NativeWindow.Callback(HWND hWnd, UInt32 msg, WPARAM wparam, LPARAM lparam)
```

对应 WER 事件：异常码 `0xc000041d`（STATUS_FATAL_USER_CALLBACK_EXCEPTION）、故障模块 KERNELBASE.dll。

读法（**这一串是关键**）：

1. 有个异常抛在 **WinForms 的窗口消息回调**里（`NativeWindow.Callback`）——
   也就是托盘菜单项 / 托盘图标点击这类回调；
2. WinForms 的默认策略是弹 `ThreadExceptionDialog`（「出现了一个未处理的错误」）；
3. **这个对话框的构造函数自己要取系统图标**（`SystemIcons.GetStockIcon`），
   在当时的进程状态下这一步抛了 `ArgumentException`；
4. 二次异常从 WndProc 里逃出去 → CLR 判定为「用户回调里的致命异常」→ **进程直接死**。

也就是说：**一个本可恢复的小异常，被 WinForms 的错误对话框变成了致命崩溃。**
（同一个崩溃签名在 2026-11-29 19:52 也出现过一次，是这个坑的复发。）

补充实测：`SystemIcons.GetStockIcon` 在**正常上下文**里是好的（单独跑一个小程序：Error/16/32/0/Warning 全部 ok），
所以那次的失败是**进程当时的状态**造成的（那个时间点程序正处于被卡死、资源紧张的状态，
而 v1.8.1 刚修过「渲染目标死掉 → OutOfMemoryException」那条线，见 [26](../design/26-render-failure-recovery.md)）。
**结论不变：不能依赖 WinForms 的错误对话框，它在这台机器上随时可能二次崩溃。**

修法：

- `App.Main` 里 `Application.SetUnhandledExceptionMode(CatchException)` +
  `Application.ThreadException += …`（**只记日志，绝不弹窗**）；
- 所有托盘回调（菜单项 Click、菜单 Opening、托盘图标 MouseClick）自己 `try/catch`（`TrayIconController.Guard`）；
- `Notify()`（托盘气泡）自己兜异常 —— WinForms 的 `ShowBalloonTip` 在**提示文字为空时直接抛 ArgumentException**，
  而提示文字来自插件返回值，完全可能是空串；
- 再加 `AppDomain.UnhandledException` 与 `TaskScheduler.UnobservedTaskException` 两层兜底日志。

**验证（canary）**：故意在 `ContextMenuStrip.Opening`（一个 WinForms 消息回调）里抛异常，
结果：日志出现 `WinForms 线程异常（已拦截，不弹窗）。 :: System.InvalidOperationException: CANARY …`，
**进程存活**。修复前这同一行代码就是 14:35:46 那次崩溃。

## 落地的代码

| 文件 | 改动 |
|---|---|
| `src/ScreenMate.App/Tray/TrayIconLocator.cs` | 只查托盘窗口（`Shell_TrayWnd` / `Shell_SecondaryTrayWnd` / 溢出区弹层）；新增 `GetTrayAreas()` / `IsInTrayArea()`；删掉全桌面遍历 |
| `src/ScreenMate.App/Tray/TrayIconController.cs` | UIA 查询挪到后台线程（结果进缓存，700ms 内复用）；悬停判定改用 `TrayHoverDetector`；所有 WinForms 回调包 `Guard`；`Notify()` 兜异常；`LoadIcon()` 兜异常 |
| `src/ScreenMate.Core/Tray/TrayHoverDetector.cs`（新） | 悬停判定纯逻辑（500ms 延迟 / 扫过不弹 / 浮窗上保持 / 离开收起） |
| `src/ScreenMate.App/App.xaml.cs` | WinForms `CatchException` + `ThreadException` 兜底；`AppDomain` / `TaskScheduler` 兜底日志 |
| `tests/ScreenMate.Core.Tests/TrayHoverDetectorTests.cs`（新） | 悬停判定 8 条单测 |
| `tools/regression/tray-hover-check.ps1`（新） | 真机回归：找到托盘图标 → 悬停 → 断言「没有 CPU 尖峰」且「浮窗出现」 |

## 遗留 / 边界

- **原始异常是什么**：崩溃现场被 WinForms 的对话框吃掉了（对话框自己先崩了），
  没有留下原始异常的堆栈。现在起：任何 WinForms 回调的异常都会被**记进日志**（带完整堆栈），
  下次再发生就能直接定位；本次靠「不再走那条路径」保证**即使再发生也不死进程**。
- UIA 依然是「找一个没有 Win32 API 的东西」的权宜之计（托盘按钮没有公开的 Win32 查询接口，
  `Shell_NotifyIconGetRect` 那条路实测走不通，见 AGENTS.md）。
  现在把它限制在「托盘窗口 + 后台线程」这个可控范围内。
