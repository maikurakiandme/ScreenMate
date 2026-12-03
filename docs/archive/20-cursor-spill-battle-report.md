# 20 光标跨屏碎片：完整战报与交接（2026-11-29）

> 📦 **已归档**（2026-12-03，从 `docs/design/` 移入）——本文不是现行方案，不要照着实现。现行替代见 [docs/README.md 的归档清单](README.md)。

> **⚠️ 阅读前先看 docs/design/21**（2026-11-29 晚）：本战报之后，方案换了一条路——
> 不再跟硬件平面抢时序，而是**把光标位图在接缝侧裁透明**（碎片在物理上不存在）。
> 战报里 8 连败的共同死因（隐藏/替换被 `SetCursor` 恢复）被结构性绕开。
> 另：战报记录的「智能模式」实现已删除（含 `seamRight=0` 等实锤 bug，见 21 §二）。

> **给新会话的你**：这是 v1.5.1 光标碎片问题的完整调研/实验/结论记录。
> 问题描述：外接屏时，鼠标推到主屏右缘，**副屏左缘出现一只放大一倍的鼠标箭头**（异缩放 200%/100%）。

## 一、根因（确定性结论）

**MPO（Multi-Plane Overlay）硬件光标平面跨 GPU 交接**。

本机：主屏 2880×1800@192dpi（AMD 核显）+ 副屏 2560×1080@96dpi（NVIDIA RTX 4060）。
开着 MPO 时，光标画在 GPU 硬件叠加平面上，**跨输出时两个输出各画一部分、不按边界裁剪**。
异缩放下那段按主屏 200% 栅格化 → 在 100% 副屏上就是**放大一倍**的箭头。

**硬件平面在鼠标移动时即时更新（不等帧合成），应用层永远慢一帧。**

## 二、尝试过的所有方案与结果

| # | 方案 | 碎片 | 边缘可达 | 结论 |
|---|---|---|---|---|
| 1 | `ClipCursor` 保守模式（墨迹内缩 22px） | ✅ 无 | ❌ 差 11 逻辑像素 | **唯一可靠解法**，但右下角「显示桌面」等够不到 |
| 2 | `MagShowSystemCursor` 隐藏 | ❌ | ✅ | 鼠标一动就被 `SetCursor` 恢复 |
| 3 | 1ms 补隐藏循环 | ❌ | ✅ | 追不上硬件平面即时绘制 |
| 4 | 透明位图替换（`SetSystemCursor`） | ⚠️ 部分 | ✅ | 替换生效前有 0~16ms 窗口期 |
| 5 | `WH_MOUSE_LL` 钩子实时替换 | ❌ 更差 | ✅ | 钩子超时被系统移除；`SetSystemCursor` 太慢 |
| 6 | `SetCapture` + 转发输入 | ❌ | ✅ | 跨线程限制（窗口在 UI 线程，捕获在定时器线程） |
| 7 | 全程透明替换 + 自绘光标 | ❌ | ✅ | **主屏正常了，但副屏碎片回来了**（GPU 硬件平面不受 `SetSystemCursor` 控制？） |
| 8 | 自绘光标覆盖 | ❌ | ✅ | 硬件平面在所有窗口**之上**，盖不住 |

## 三、关键发现（新会话必须知道）

### 3.1 Win32 结构体布局（三个隐形 bug，已修）

| 结构体 | 正确布局 | 之前写的 | 后果 |
|---|---|---|---|
| `ICONINFO` | `{hbmMask, hbmColor, xHotspot, yHotspot}` = 24 字节 | Win3.1 老布局（`fIcon` 在前） | 光标墨迹**从来没读到过** |
| `CURSORINFO` | `{cbSize, flags, hCursor, ptScreenPos}` = 24 字节 | 漏了 `flags` | `GetCursorInfo` 一直静默失败 |
| 1bpp DIB | **MSB 优先**（左像素在高位） | 按 LSB 读 | 墨迹范围整个错位 |

另外：光标掩码位图是「上 AND、下 XOR」**双倍高** → 光标高度 = 掩码高度 / 2。

### 3.2 隐藏系统光标的唯一有效方式

`MagShowSystemCursor` **只在有 MAG_FILTER 宿主窗口时才生效**（类名 `"Magnifier"`）。
必须**先 `MagInitialize` 再建 MAG_FILTER 窗口**（反过来 err=1407）。
但即使隐藏成功，鼠标一动就被 `SetCursor` 恢复 → 不可靠。

### 3.3 `SetSystemCursor` 的坑

- **会销毁传入的句柄** → 保存原始光标必须先 `CopyCursor`
- 每次 `CopyCursor` 创建新句柄 → 不释放会泄漏 → 反复进出后崩溃
- **可能不影响 GPU 硬件光标平面**（最新实验：全程替换透明后主屏正常但副屏碎片仍在）

### 3.4 `SetCapture` 的坑

窗口在 UI 线程创建 → `SetCapture` 必须在 UI 线程调用 → 从定时器线程调**静默失败**。

### 3.5 `catch (Exception)` 接不住 `AccessViolationException`

野句柄交给 GDI → 进程直接消失（默认策略下 AV 不进 catch）。
必须**先校验句柄/尺寸**，位图结构尾部垫字节防越界写。

## 四、当前代码状态

- 构建 ✅ 0 警告 0 错误
- 测试 ✅ 409 项全过
- 设置默认 = `conservative`（用户实际用 `smart` 测了最后几轮）
- `smart` 模式 = 全程透明替换 + 自绘光标（碎片问题未解决）
- `conservative` 模式 = `ClipCursor` 墨迹内缩 22px（碎片消失，但边缘差 11 逻辑像素）

## 五、下一步建议（给新会话）

### 方向 A：接受保守模式（最快）
把保守模式的内缩从 22px 进一步优化（比如只内缩右侧，上下不缩），减少「够不到」的范围。
右下角「显示桌面」按钮在屏幕最右下角，可能需要单独处理（比如热键、或该按钮的点击区域扩大）。

### 方向 B：研究 GPU 硬件光标平面的可控性
`SetSystemCursor` 可能不影响硬件平面。需要研究：
- DirectX 的 `SetCursor` / `SetCursorProperties` 是否能控制硬件光标
- `IDXGIOutput` / `IDXGISwapChain` 的光标接口
- WDDM 驱动层面有没有裁剪光标的 API

### 方向 C：改变显示拓扑
在主屏和副屏之间插入一个「虚拟间隙」（比如把副屏右移 30px），
让光标位图溢出到间隙里（不可见）而不是副屏上。
代价：改用户显示设置（红线）、间隙处鼠标经过会消失。

### 方向 D：关 MPO（最彻底）
`HKLM\SOFTWARE\Microsoft\Windows\Dwm` → DWORD `OverlayTestMode=5` → 重启。
光标改由 DWM 软件合成 → Windows 自己按输出裁剪 → 碎片彻底消失。
代价：关闭硬件叠加层，视频/游戏可能掉帧。NVIDIA 提供 `mpo_restore.reg` 可还原。
**改系统注册表需要用户点头。**

## 六、文件清单

| 文件 | 状态 | 说明 |
|---|---|---|
| `src/ScreenMate.Core/Takeover/CursorBoundary.cs` | ✅ 已修 | 墨迹内缩几何（三个 bug 修复） |
| `src/ScreenMate.Core/Takeover/SeamCursorZone.cs` | ✅ 新增 | 接缝带几何 + 动态提前量 |
| `src/ScreenMate.Core/Takeover/CursorBitmapOps.cs` | ✅ 新增 | 位图缩放/裁剪 |
| `src/ScreenMate.App/Interop/SystemCursorReader.cs` | ✅ 已修 | 读光标位图（三个 bug 修复 + 加固） |
| `src/ScreenMate.App/Interop/Win32SoftwareCursor.cs` | ✅ 新增 | 自绘光标 |
| `src/ScreenMate.App/Interop/MouseVelocityHook.cs` | ✅ 新增 | WH_MOUSE_LL 钩子 + 透明替换 |
| `src/ScreenMate.App/Interop/CursorGuard.cs` | ✅ 新增 | 崩溃恢复光标看门狗 |
| `src/ScreenMate.App/Interop/MultiPlaneOverlayProbe.cs` | ✅ 新增 | MPO 状态探测 |
| `docs/research/06-cursor-spill-across-monitors.md` | ✅ | 完整调研 |
| `docs/archive/17-cursor-seam-software-cursor.md` | ✅ | 智能模式方案 |
| `docs/archive/18-mouse-input-proxy.md` | ✅ | 输入代理设计（未完全实现） |
