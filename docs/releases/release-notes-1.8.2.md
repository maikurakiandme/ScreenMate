# ScreenMate 1.8.2

修「鼠标移到系统托盘图标上 → 浮窗显示信息出不来 → 整个系统卡顿 → 软件崩溃退出」。

## 根因（一整条因果链，不是三个独立的 bug）

**① 托盘图标定位在 UI 线程上遍历了「全桌面」的 UIA 子树**

UIA 子树有多大，取决于**别的程序**，不取决于我们。本机实测：任务栏 31ms、Edge 80ms，
而某个 Electron 应用的一棵子树要 **9.2 秒**。这段代码跑在 UI 线程上、每 250ms 跑一次、
结果只缓存 2 秒 → 光标一靠近任务栏，界面就被反复卡死 9~20 秒：
托盘浮窗永远弹不出来、程序被判「未响应」、系统整体发卡。

**② 溢出区第一排的图标根本触发不了悬停**

旧代码用「任务栏矩形向上扩 340 像素」判断光标是否在托盘附近；
实测溢出区弹层第一排离任务栏 354 像素 → 落在范围外。

**③ 崩溃：WinForms 的错误对话框把「可恢复的小异常」变成「致命崩溃」**

Windows 事件日志（.NET Runtime 1026，2026-12-02 14:35:46）：

```
System.ArgumentException: Win32 handle that was passed to Icon is not valid or is the wrong type.
   at System.Drawing.SystemIcons.GetStockIcon(...)
   at System.Windows.Forms.ThreadExceptionDialog..ctor(Exception t)
   at System.Windows.Forms.Application.ThreadContext.OnThreadException(Exception ex)
   at System.Windows.Forms.NativeWindow.Callback(...)
```

异常码 `0xc000041d`（STATUS_FATAL_USER_CALLBACK_EXCEPTION）。
即：托盘回调里抛了异常 → WinForms 默认弹 `ThreadExceptionDialog` →
**该对话框构造时取系统图标又抛了** → 二次异常逃出窗口过程 → 进程直接死。

## 改了什么

- 托盘图标**只在托盘相关窗口里找**（任务栏 + 溢出区弹层），实测 20~40ms，且与第三方程序无关；
- UIA 查询**挪到后台线程**，UI 线程一秒都不等它（并加了「查询卡死」的熔断）；
- 「光标是否在托盘附近」改用托盘窗口的**真实矩形**，溢出区第一排也能触发；
- **WinForms 永远不弹自己的错误对话框**：改成 `CatchException` + 自己处理并记日志；
  所有托盘菜单项 / 托盘图标点击回调自己 try/catch；
- 悬停判定下沉到 Core（可单测，新增 8 项单测）。

## 验证

- 525 项单测 + 38 项前端单测全过；
- 真机实测：悬停托盘图标 → 浮窗 0.8 秒内出现，CPU 增量 0.03 秒/秒（修复前是 9~20 秒卡死）；
- canary 实测：在 WinForms 消息回调里故意抛异常 → 记日志、**进程存活**（修复前这就是那次崩溃）。

完整分析见仓库 `docs/design/27-tray-hover-freeze-and-crash.md`。
