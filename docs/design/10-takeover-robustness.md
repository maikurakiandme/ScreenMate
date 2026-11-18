# 10 接管健壮性（M12）

> 状态：**已实现并真机复验**（2026-11-18）。来源：真机回归发现的问题（详见 docs/research/05-real-screen-regression.md）。
> 上游：docs/design/01-v1-architecture.md「实现约束」与「验证计划」。

## 结论先行

1. **跨 DPI 搬运窗口有两种正确姿势，按目的分**：
   - **只要挪位置（窗口守卫）** → 用 `SWP_NOSIZE` 单次移动，窗口物理尺寸原样保留。
     一次调用同时改位置+尺寸时，尺寸会按「调用方线程的 DPI 上下文」换算进目标窗口的坐标空间，跨异缩放屏会被缩放。
   - **要落到指定区域（托管窗口）** → **先只移动（SWP_NOSIZE）→ 窗口完成 DPI 切换 → 再按目标屏的像素设尺寸**。
2. **还原也要分两步**：`SetWindowPlacement` 的尺寸会被按 96dpi 虚拟化放大（实测 2160x1242 → 4320x1830）。
   保留它只用来恢复显示状态（最大化/最小化），位置与尺寸改用两段式移动精确放回。
3. **看门狗间隔从 1s 降到 250ms**：外部程序解除裁剪后，光标能越过边界的最坏时间 ≈ 看门狗间隔（实测 0.9s → 0.26s）。
4. **裁剪要能自检**：引擎每次重申前先回读当前裁剪，发现被外部改写/解除 → 自动恢复 + 记日志 + 一次性托盘提示（不再静默纠正）。
5. **容器 z 序要有守护，但只在真被盖住时才动作**：3s 一轮检查（EnumWindows 按 z 序自上而下枚举），
   找到容器之上、与容器区域相交的**外部可见窗口**才重新置顶；被托管的宿主窗口豁免（它本来就该压在容器上面）。

## 1. 跨 DPI 搬运（托管窗口 + 窗口守卫）

### 现象与根因

混合 DPI（主 200% / 副 100%）下：

| 操作 | 期望 | 实测（修复前） |
|---|---|---|
| 托管到副屏左半 | 1280x1080 | **640x540**（÷2） |
| 退出接管还原 | 2160x1242 | **4320x1830**（×2） |

根因有两层：

- **一次调用改位置+尺寸**：尺寸按窗口原所在屏的 DPI 解释，跨屏后被系统按 DPI 比例缩放；
- **还原走 SetWindowPlacement**：其 `rcNormalPosition` 的尺寸按 96dpi 虚拟化空间解释，放到 200% 屏上就翻倍。

### 实现

**托管窗口**（`Win32HostedWindowService.Move`）要落到指定区域（整屏/左半/…），必须精确控尺寸，用两段式：

```csharp
// 1) 只移动：窗口跨屏，系统切换它的 DPI 上下文（SWP_NOSIZE）
SetWindowPos(handle, ZERO, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
// 2) 再设尺寸：此时尺寸按目标屏的像素解释
SetWindowPos(handle, ZERO, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
```

**窗口守卫**（`Win32WindowMover.Move`）的职责只是「把越界的窗口搬回主屏」，**不应该顺手改用户的窗口大小**，
所以只挪位置、不动尺寸：

```csharp
SetWindowPos(handle, ZERO, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
```

跨缩放屏时，**物理尺寸按 DPI 比例变化是 Windows 自己的行为**（用户感知的不变量是**逻辑尺寸不变**）：
实测窗口在副屏（96dpi）400x300 → 搬回主屏（192dpi）后物理 800x600，逻辑宽都是 400。
所以断言要写「逻辑尺寸不变」，而不是「物理尺寸不变」。

**守卫的判定条件**：只看「与副屏相交」太粗 —— 宽度超过主屏的窗口（2906 宽 vs 主屏 2880）会探出副屏 26 像素，
会被当成越界窗口反复搬动。改为「重叠面积超过窗口自身面积的一半」（`ScreenRect.IsMostlyOn`）。
另外要**排除系统外壳窗口**（桌面 Progman、壁纸宿主 WorkerW、任务栏、输入法浮窗）——
它们天然铺满虚拟桌面，不排除的话守卫每 500ms 就会搬一次桌面（纯浪费 + 刷日志）。

> 注意：把「位置+尺寸」放在一次调用里，在跨 DPI 时会让尺寸被缩放（实测请求 1280x1080 实际 640x540）。
> 而拆成两段式之后，如果第二段仍然带尺寸，尺寸会按新上下文再换算一次（实测出现 664x404 这种怪尺寸）。
> 所以：**要么只挪位置，要么严格两段式**，不能混。

还原（`RestorePlacement`）：

1. `SetWindowPlacement` 只负责恢复显示状态（最大化/最小化）；
2. 额外记住当时的**物理矩形**（`GetWindowRect`），还原时用两段式移动精确放回；
3. 最大化状态不插手尺寸（最大化时大小由系统决定）。

> 注：窗口守卫原本也有同样的问题（搬移时尺寸会被顺手改掉），因为守卫每 500ms 重扫一次，
> 第二次扫描会把它纠正回来，肉眼看不出来；但那 500ms 内窗口是变形的。改成「只挪位置」后，尺寸始终不变。

## 2. 裁剪自检与看门狗节奏

- `ICursorClipper` 新增 `GetCurrentClip()`（Win32 实现用 `GetClipCursor`，本进程 Per-Monitor V2 → 物理像素；未裁剪时返回 null）。
- `CompatDisplayEngine.ReassertCursorClip()`：先读当前裁剪 → 与期望矩形不一致则判定「被外部动过」→ 记日志 + 上报 → 再重申裁剪。
  上报做 10s 节流，避免日志刷屏。
- App 侧：首次检测到被篡改时弹一次托盘气泡（「检测到外部程序动过光标裁剪，已自动恢复」）。
  安全相关的必须让用户看见，但不必每次都弹。
- `TakeoverController.WatchdogInterval`：1s → **250ms**。
  代价：每秒 4 次 `ClipCursor` 调用，实测无感（幂等操作）。

**为什么 250ms**：光标能越过边界的最坏时间 ≈ 看门狗间隔。真机实测 1s 间隔时暴露窗口 0.9s，250ms 后 0.26s。
再短收益递减（<100ms 只会徒增 CPU 与日志噪音）。

## 3. 容器 z 序守护

`ScreenContainerWindow.EnsureTopmost(exempt)`：

- 用 `EnumWindows` 的枚举顺序（= z 序，自上而下）找到容器之上的窗口；
- 可见、非最小化、不属于本进程、不在豁免名单、且与容器矩形相交 → 判定「被盖住」；
- 被盖住才 `SetWindowPos(HWND_TOPMOST, SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE)` 重新置顶；
- 重新置顶会把宿主窗口压到容器下面 → App 侧紧接着调 `HostedAppManager.RaiseTop()` 把宿主窗口再提一次。

实现约束：**该方法运行在定时器线程上，因此只用缓存的 HWND 与目标矩形，绝不访问 WPF 属性**
（初版直接读 `IsVisible` / `SurfaceRect`，真机跑出 `调用线程无法访问此对象` 异常，已改为 UI 线程写入缓存字段）。

## 4. 验证

- 单测（`CompatDisplayEngineTests`，8 项）：裁剪生效、外部篡改能被发现并恢复、节流只报一次、
  未被篡改不报、解锁手势期间不重裁、退出接管释放裁剪、看门狗间隔上限锁死。
- 真机（`tools/regression/real-screen-regression.ps1`）：
  - `hosted` 阶段：托管尺寸 1280x1080 精确、还原 2160x1242 精确、topmost 层还原正确；
  - `basic` 阶段：外部解除裁剪的最坏暴露窗口 0.18–0.26s；窗口守卫搬回主屏且**逻辑尺寸不变**；
  - `zorder` 阶段：无标题置顶窗压住副屏 → 容器 3s 内回到它上面；
  - 发布版产物（`dist\ScreenMate\ScreenMate.App.exe`）用同一套脚本复跑，37 项全过。

## 5. 不做 / 边界

- 不做「用 `SetProcessDpiAwarenessContext` 改目标进程感知」——那是改别的进程，Windows 不允许。
- 不做「按 DPI 比例手工缩放请求尺寸」——规则随 Windows 版本与窗口类型变化（实测 SetWindowPos 与 SetWindowPlacement 规则不同），
  两段式移动是唯一稳定且可验证的做法。
- z 序守护只在接管态运行；正常模式不管 z 序。
- 守护不处理「屏幕保护程序/锁屏」这类系统级覆盖（那些本来就在最上面）。
