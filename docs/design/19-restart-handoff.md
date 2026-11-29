# 重启后交接（2026-11-29）

> 你在重启前说要继续。重启后**先看这份**，知道当前状态和下一步。
> 完整上下文在 `docs/design/17` 和 `docs/design/18`。

## 当前状态

| 项 | 状态 |
|---|---|
| 光标碎片根因 | **MPO 硬件光标平面跨 GPU 交接**（不是 Windows 不裁剪光标） |
| 已完成 | 智能模式（自绘 + 隐藏 + 1ms 补隐藏）、自动模式（按 MPO 状态选策略）、409 项测试全过 |
| 已修复的底层 bug | ① `ICONINFO` 布局错（Win3.1 老布局）→ 光标墨迹从没读到过；② `CURSORINFO` 漏 `flags` → `GetCursorInfo` 一直静默失败；③ 1bpp DIB 的位序反了（MSB 优先）→ 墨迹范围算错；④ 掩码位图「AND+XOR」双倍高没处理 |
| 保守模式内缩量 | 64px 兜底 → **真实墨迹 24px**（200% 下 12 逻辑像素） |
| 未做 | 终极方案（鼠标输入代理，docs/design/18）—— 已设计未实现 |
| 测试 | 409 项全过 |

## 重启前已完成的操作

1. **DWM 已重启**（结束 dwm.exe，屏幕黑闪了一下）→ 缓存已清
2. **NVIDIA 驱动已升级**（566.92 → 2140）→ **但没重启电脑** → 新驱动还没加载

## 重启后三步（按顺序）

### 第一步：启动应用（`StartWithWindows` 是关的，不会自启）

```powershell
cd C:\Users\maiku\OneDrive\Personal_Files\DEEP\Agent_Files\ScreenMate
powershell -NoProfile -ExecutionPolicy Bypass -File .pi\launch-verify.ps1
```

或手动启动 `src\ScreenMate.App\bin\Debug\net10.0-windows\ScreenMate.App.exe --takeover`

### 第二步：验证碎片

快速甩鼠标到**主屏最右缘** 5~10 次，看副屏左缘：
- **碎片消失** → NVIDIA 驱动修好了跨屏光标交接 → 设置 → 副屏 → 光标边缘行为切 **「精确」**
  （此时 MPO 仍开着但光标平面不再跨屏溢出，精确模式由 Windows 自己裁剪，边缘可达 + 零开销）
- **碎片仍在** → MPO 是真根因 → 走下一步

### 第三步（如果碎片仍在）：决定是否上终极方案

**选项 A**：关 MPO（`OverlayTestMode=5` + 重启，NVIDIA 官方方案）
- 光标改由 DWM 软件合成 → Windows 自己按输出裁剪 → 碎片彻底消失
- 代价：关闭硬件叠加层 → 视频/游戏可能掉帧或闪烁（NVIDIA 提供 mpo_restore.reg 可还原）
- **改注册表需要你点头**（红线）

**选项 B**：上终极方案（鼠标输入代理，docs/design/18）
- 隐藏 + `SetCapture` 抢鼠标 → 底下窗口收不到 `WM_MOUSEMOVE` → 没人 `SetCursor` → 隐藏永远保持
- 隐藏状态下硬件光标**不绘制** → 越不越界都无所谓 → **零碎片**
- 代价：要转发鼠标输入（悬停 + 移动）；OLE 拖放可能失效；独占全屏不适用
- 按下鼠标时把捕获交还给目标窗口 → **拖拽、右键菜单、双击、滚轮走原生路径**
- 做成独立开关，默认关，设置页写清取舍

## 日志位置

`%APPDATA%\ScreenMate\logs\screenmate-*.log`

关注：
- `光标边界模式（自动）`：自动选了哪个模式
- `接缝接管带`：接缝带宽度和范围
- `光标度量`：位图尺寸 + 墨迹范围（验证底层 bug 修对了）
- `接缝自绘光标`：接管/交回
- `[接缝自绘]`：自绘光标状态

## 文件位置

| 文件 | 作用 |
|---|---|
| `docs/design/17-cursor-seam-software-cursor.md` | 智能模式方案 |
| `docs/design/18-mouse-input-proxy.md` | 终极方案设计（未实现） |
| `docs/research/06-cursor-spill-across-monitors.md` | 完整调研（含 MPO 根因） |
| `src/ScreenMate.App/Interop/MultiPlaneOverlayProbe.cs` | MPO 状态探测 |
| `src/ScreenMate.App/Interop/Win32SoftwareCursor.cs` | 自绘光标 |
| `src/ScreenMate.App/Interop/SystemCursorVisibility.cs` | 隐藏系统光标（MAG_FILTER） |
| `src/ScreenMate.App/Interop/CursorGuard.cs` | 崩溃恢复光标看门狗 |
| `src/ScreenMate.Core/Takeover/SeamCursorZone.cs` | 接缝带几何 |
| `src/ScreenMate.Core/Takeover/CursorBitmapOps.cs` | 位图缩放/裁剪 |
