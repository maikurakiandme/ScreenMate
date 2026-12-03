# 26 — 渲染目标死掉：自愈与异常提醒节流

> 2026-12-02。结论先行：**弹窗轰炸是我们自己的 bug，渲染目标死掉是 WPF/GPU 层的宿命**。
> 本次修复 = ①同一错误 10 分钟内只提醒一次（重复计数汇总）；②渲染目标死掉自动换新窗口自愈；
> ③旧 WebView2 在途桥消息回复不再抛错。

## 一、现象

用户反馈：**一直弹「出现了一个未处理的错误（已记录到日志）」**。

日志（`%APPDATA%\ScreenMate\logs\screenmate-20261202.log`）：59 条同源异常，成簇出现
（10:01:32–10:01:48、13:04:49–13:06:05），每条都是：

```
System.OutOfMemoryException: Insufficient memory to continue the execution of the program.
   at System.Windows.Interop.HwndTarget.UpdateWindowSettings(...)
   at System.Windows.Interop.HwndTarget.OnShowWindow(...) / HwndTarget.UpdateWindowPos(...)
   at System.Windows.Interop.HwndSource.HwndTargetFilterMessage(...)
   at MS.Win32.HwndWrapper.WndProc(...)
```

## 二、结论：两个问题，一真一假

### 1. `OutOfMemoryException` 不是缺内存（WPF/GPU 层，应用层修不了根）

机器 32GB 内存、当时空闲 16GB。这是 **WPF 渲染目标/渲染通道死掉**的固定报错形态：
`HwndTarget.UpdateWindowSettings` 走 `DUCE.Channel.SyncFlush` 同步渲染通道，
通道/设备没了就把 HRESULT（E_OUTOFMEMORY 一类）翻译成 `OutOfMemoryException`
——dotnet/wpf#128 / #7378 / #3633 / #10192 全是同类，常见触发是 GPU 设备重置
（驱动更新、睡眠/锁屏恢复、混合显卡跨 GPU 交接、DWM/MPO 变化）。

**死掉后不会自愈**：该窗口的每一条窗口消息（`WM_SHOWWINDOW`、`WM_WINDOWPOSCHANGED`）
都会再抛一次。我们已实测确认「给 WPF 窗口疯狂挪/改尺寸/显隐/息屏」复现不出来
——触发条件在 GPU/驱动层，应用层无法稳定复现，也就修不到根。

### 2. 「一直弹」是我们自己的 bug（已修）

`OnDispatcherUnhandledException` 每次都 `_tray.Notify(...)`；
而 z 序守护每 3 秒 `SetWindowPos` 一次、托盘悬停每次都重定位浮窗
→ 每条消息都是一次异常 → 每次异常都是一条托盘气泡 → **轰炸**。
日志同样被几十份完整堆栈刷屏（单日 140KB）。

## 三、修复（本次落地）

| 项 | 做法 | 位置 |
| --- | --- | --- |
| 弹窗节流 | 同一错误指纹（类型 + 堆栈首帧）10 分钟内只提醒一次；重复的计数，随下次提醒汇总；日志同样按爆发段去重 | `Core/Diagnostics/ErrorAlertThrottle.cs`（纯逻辑，单测 8 项） |
| 渲染失败判定 | OOM + 堆栈含 `HwndTarget`/`DUCE`、或 `UCEERR_RENDERTHREADFAILURE (0x88980406)`、或 InvalidOperationException 提 render thread | `Core/Diagnostics/RenderFailureClassifier.cs`（纯函数重载，单测 7 项） |
| 自愈 | 判定为渲染目标死 → **换掉窗口**（新 HwndTarget = 新渲染目标）：容器窗口整个重建（WebView2 跟着重载，`DashboardReady` 会补发接管/编辑状态）。3 分钟内不重试（GPU 没恢复时重建也白建） | `App.xaml.cs` `RecoverFromRenderFailure()` |
| 在途桥消息 | 换窗口时旧 WebView2 上的在途响应会打到已释放的控件 → `respond` 一抛，`BridgeDispatcher` 又拿它当调用失败再回一次错（连环报两串）。改成 `TryUseCore`：目标没了就丢弃，不抛 | `Hosting/DashboardHost.cs` |

恢复链路已实测（临时钩子触发）：`触发渲染目标恢复` → 1.5s 内新窗口 + 重载插件 +
`渲染目标已恢复：容器窗口已重建` → 新仪表盘导航成功，接管继续，无 ERROR。

> 📌 2026-12-03 更新（[29](29-tray-tooltip-fallback.md)）：自绘托盘浮窗已删除，
> 恢复时不再需要丢弃「托盘信息区」，恢复只重建容器窗口。

## 四、为什么自愈只做「换窗口」

- `HwndTarget` 的渲染目标死了不会自己活过来；`RenderMode = SoftwareOnly` 之类的原地切换
  同样要走 `UpdateWindowSettings`（会再抛），不可靠。
- 换窗口 = 新 HwndTarget = 新渲染目标，是唯一确定性的恢复手段；
  代价是仪表盘重新加载 2~3 秒（可接受：本来已经黑屏/报错）。
- 谁死换谁换不了——异常在窗口过程里抛出，到 Dispatcher 时**已经不知道是哪个窗口**；
  所以容器整个重建（托盘提示是纯文本，没有窗口，不需要重建）。

## 五、遗留

- **根因（GPU/驱动层）不可修**：触发条件无法在应用层稳定复现。若用户机器上复发频繁，
  下一步排查方向是显卡驱动版本与 MPO（`MultiPlaneOverlayProbe` 已有探测，可对照日志时间点）。
- 真机回归脚本没有覆盖「渲染目标死掉」场景（无法稳定制造），恢复链路靠手动钩子验证过一次。
