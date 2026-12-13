# 05 真机回归记录（混合 DPI 环境）

> 结论先行：**2026-11-18 在有外接屏的环境跑完一轮真机回归，v1 主链路全通；发现 3 个真问题（1 个高优先级、2 个体验级），已修并复验。**
> 环境：主屏 2880x1800@200%（逻辑 1440x900）+ 副屏 2560x1080@100% @(2880,381) —— 混合 DPI，且副屏在主屏**右侧**（非下方）。
> 方法：脚本做「预言机」——显示器矩形、窗口矩形、z 序都由脚本独立枚举（EnumDisplayMonitors / EnumWindows），
> 不读 ScreenMate 自己的日志来证明自己；应用侧只作为被测对象。脚本见 `tools/regression/real-screen-regression.ps1`。

> **⚠️ 全量回归不是每轮都跑**：2026-11-29（v1.6.0）后只有 2026-12-03（v1.9.2 发版前，含 hosted/zorder/interact/GDI）
> 与 2026-12-10（v1.14.0 发版前，basic 四轮复跑）两轮，历史记录见 [regression-reports/](regression-reports/README.md)。
> 发版前请按 [07 真机回归清单](07-regression-checklist-v1.7plus.md) 逐条跑。

## 1. 回归清单与结果

脚本阶段（`.pi/generated-regression/phase-*.md` 为每次运行的报告；**跑完的原始报告要归档到
[regression-reports/](regression-reports/README.md)**，`.pi/` 不进版本库，清一次就没了）：

| 阶段 | 覆盖 | 结果 |
|---|---|---|
| `basic` | 接管启动 / 容器定位 / 仪表盘 / 壁纸（图片）/ 数据桥 / 裁剪 / 窗口守卫 / 外部干扰 / 紧急恢复 / 容器撤下 | 18/18 通过 |
| `hosted` | 宿主应用窗口搬运到副屏 + 退出接管后还原（含 topmost 层还原） | 首轮 5/7 → 修复后 7/7 |
| `hotplug-*` | 真机拔线 → 降级 → 插线 → 自动恢复 | 全通过 |
| `zorder` | 容器被别的窗口盖住 → 自动重新置顶 | 4/4 通过 |
| `interact` | 副屏交互模型（锁定/解锁/点击落点/误触） | 7/7 通过 |

关键实测数据：

| 项 | 实测 |
|---|---|
| 容器覆盖副屏 | 物理像素精确相等：2880,381 2560x1080 |
| 光标裁剪 | 回读 GetClipCursor == 主屏矩形 0,0 2880x1800 |
| 窗口守卫 | 把 800x600 的记事本拖到副屏 → 0.5s 内搬回 (200,481)，尺寸不变 |
| 外部程序解除裁剪 | 看门狗自动恢复；**修复前最坏暴露窗口 0.9s，修复后 0.26s** |
| 视频壁纸真副屏帧率 | 2560x1080 @ 30fps 素材 → 实际呈现 **30.1 fps**（满帧） |
| 拔线 | 日志「副屏断开，已进入降级模式」；裁剪释放；容器撤下 |
| 插线 | 日志「副屏已恢复，接管重新启用」；容器精确复位到 2880,381 2560x1080；裁剪恢复 |

## 2. 发现的问题（均已修，见 docs/design/10-takeover-robustness.md）

### P1（高优先级）宿主窗口跨 DPI 搬运：尺寸减半 / 还原后翻倍

- 现象：把记事本托管到副屏左半（期望 1280x1080）实际得到 **640x540**；退出接管还原后变成 **4320x1830**（原 2160x1242 的两倍）。
- 根因：`SetWindowPos` 一次调用同时改位置与尺寸时，尺寸按窗口**原来所在屏的 DPI** 解释；跨到异缩放屏后被按比例缩放。
  `SetWindowPlacement` 还原时同理，尺寸被按 96dpi 虚拟化放大。
- 影响：v1 只在「主屏 200% + 副屏 100%」这类混合 DPI 下暴露，纯 100% 环境测不出来。

### P2（体验级）外部程序解除裁剪后，光标可跑到副屏近 1 秒

- 现象：看门狗间隔 1s → 外部程序 `ClipCursor` 改写裁剪后，最坏 0.9s 内光标能越过边界。
- 修复：看门狗降到 250ms，并加「裁剪自检 + 一次性托盘提示」（此前是静默纠正）。

### P3（体验级）容器 z 序无守护

- 现象：容器只在显示时提一次 topmost，被别的窗口盖住后不会自己回来。
  （设计文档 01 承诺过「容器周期性提 z 序」，但一直没实现。）
- 修复：3s 一轮 z 序检查，只在**确实被盖住**时才重新置顶（避免无谓抢 z 序）。

### P4（体验级）副屏交互：中途松开 Alt 会让点击落到主屏

- 现象：过界手势是「按住 Alt 解锁、松开裁回」。用户按住 Alt 在副屏上点击时，
  一旦中途松开 Alt，光标立刻被裁回主屏，**那一下点击就落在主屏的窗口上**（探针实测：前台窗口变成主屏的 (0,0)）。
- 修复（2026-11-18 用户定方案：只消除误触风险，不改交互模型）：
  ① 鼠标还按着时不裁回 —— 等鼠标松开再裁回（`InputModeWatcher` 推迟锁定）；
  ② 拦掉 Alt+点击（Chromium 把 Alt+点击当「下载链接」）—— 页面捕获阶段拦截，
     网页壁纸 iframe 加 `sandbox`（不带 allow-downloads）屏蔽下载。
- 修后实测：鼠标按住时松开 Alt → 光标留在副屏 (3180,581)；松开鼠标 → 裁回主屏 (2879,581)。
- 固有边界（保留）：**没按住 Alt 时点击仍会落在主屏** —— 这是模型本身决定的，不是 bug。

### P5（体验级）焦点切换会清掉裁剪 → 光标漏进副屏（2026-11-28）

- 现象（用户反馈）：「启用接管后，鼠标移到屏幕边缘仍然能往第二屏移动一点点，会露出去一点鼠标边」。
- 根因：**Windows 切换前台窗口时会清掉光标裁剪矩形**（窗口获得焦点时的默认行为）。
  实测：点击另一个窗口后 7.6ms 裁剪被清成整个虚拟桌面，220.4ms 后才被 250ms 看门狗补回 ——
  这 ~210ms 里光标完全自由，能越过主屏边界。
  此前日志里的「检测到外部程序动过光标裁剪（被改写为 0,0 5440x1800）」是**误判**：那正是 Windows 清空后的状态。
- 修复：焦点变化钩子（~2ms 补回）+ 16ms 光标硬约束（越界就拉回）+ 良性清空不再刷日志。
  修后实测：裁剪被清空的窗口 **212.8ms → 2.2ms**。详见 docs/design/10-takeover-robustness.md §2.1。

### P6（可用性）设置窗口点「保存」→ 界面卡住 → 进程崩溃（2026-11-28）

- 现象（用户反馈）：在设置里填完用量插件的 Key 点「保存」，界面卡住几秒后整个程序消失；重开后再点「保存」照样崩。
- 根因（Windows 事件日志 Application Error / .NET Runtime 1006）：
  `System.InvalidOperationException: 只有在创建 Window 之后才能为 DialogResult 属性赋值`
  → `SettingsWindow.OnSave` 给 `DialogResult` 赋值，但设置窗口是 `Show()`（非模态）打开的，
  WPF 只允许给 `ShowDialog` 打开的窗口赋 `DialogResult`。未处理异常 → 进程直接终止。
  （「取消」按钮同一个毛病；界面「卡住几秒」是 WER 生成崩溃报告的过程，不是我们的代码慢。）
- 修复：不赋 `DialogResult`，只 `Close()`；保存流程整体包 try/catch；再加一道全局兜底
  （`DispatcherUnhandledException` 记日志后继续跑，不让 UI 小错把接管模式一起带走）。
- 复验：UI 自动化点「保存」「取消」，进程存活、设置正常生效。

## 3. 顺带结案的遗留项

- `docs/research/04-video-decode-pipeline.md` 的「真副屏掉帧复核」→ 真机 30fps 满帧，页内 `<video>` 路线成立。
- `docs/research/03-headless-debugging.md` 的「待验证清单（裁剪边界 / 过界手势 / 窗口守卫 / 热插拔 / 混合 DPI）」→ 真机全部验证通过。

## 3.1 发布版产物也过了同一套回归

Debug 通过不算数：发布产物（自包含 win-x64）用同一套脚本再跑一遍：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\regression\real-screen-regression.ps1 -Phase basic -Exe dist\ScreenMate\ScreenMate.App.exe
```

结果：basic 19/19、hosted 7/7、zorder 4/4、interact 7/7 全过。
`tools/pack.ps1` 打包后还会自己跑一次自检（启动产物 → 等日志出现「接管已启用」+「仪表盘自检」→ 关掉）。

## 3.2 收尾阶段又抓到的两个问题

### P5 窗口守卫误判：桌面窗口被反复搬动

- 守卫每 500ms 扫一次，把**系统外壳窗口**（桌面 Progman、壁纸宿主、任务栏、输入法浮窗）也当越界窗口搬一次，
  一轮刷 200+ 条日志；判定只看「与副屏相交」，而**宽度超过主屏的窗口**（2906 宽 vs 主屏 2880）只探出 26 像素也被反复搬。
- 修：① 枚举时按类名排除外壳窗口；② 判定改为「重叠面积超过窗口自身面积的一半」（`ScreenRect.IsMostlyOn`）。

### P6 帧率探针测到了「还没开始播」的视频

- 帧率偶尔测出 11fps（真实稳态 30fps）—— 首轮还在解码/缓冲。
- 修：探针先等 `currentTime` 推进，再连测 3 轮 × 2 秒取最好一轮。修后连续 4 轮稳定 30.0–30.3fps。

### P7 窗口守卫的「不改尺寸」断言写错了（守卫是对的）

跨缩放屏时，物理尺寸按 DPI 比例变化是 **Windows 自己的行为**（逻辑尺寸不变才是用户感知的不变量）。
原先断言「物理尺寸不变」是错的。已改为断言**逻辑尺寸不变**（副屏 400x300@96dpi → 主屏 800x600@192dpi，逻辑宽都是 400）。
守卫实现无需改动（只挪位置、不设尺寸），另补了一行搬移日志便于回归核对。

## 4. 脚本用法

```powershell
# 基本闭环（图片壁纸 + 视频壁纸 + 帧率）
powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/real-screen-regression.ps1 -Phase basic
# 宿主应用搬运 / 还原
powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/real-screen-regression.ps1 -Phase hosted
# 容器 z 序守护
powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/real-screen-regression.ps1 -Phase zorder
# 副屏交互模型（锁定/解锁/点击落点/误触）
powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/real-screen-regression.ps1 -Phase interact
# 热插拔（需要人拔/插线，建议分 hotplug-unplug 与 hotplug-replug 两步跑）
powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/real-screen-regression.ps1 -Phase hotplug-watch
# 停止应用并还原 settings.json
powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/real-screen-regression.ps1 -Phase reset
```

注意事项：

- 脚本会**接管光标**（跑到副屏会被裁回），期间别急着操作鼠标；
- 脚本会改写 `%APPDATA%\ScreenMate\settings.json`（壁纸 / 宿主应用配置），每次运行前自动备份、结束后还原；
- 脚本进程本身必须 Per-Monitor V2 感知，否则拿到的坐标是 DPI 虚拟化后的值（脚本开头已处理）；
- 报告落在 `.pi/generated-regression/`（产物目录，不进 git）。

## 5. 摆位矩阵清单（2026-11-29 新增，当日已执行完毕）

> 结果（2026-11-29，用户真机执行）：**6 个摆位 + 每摆位热插拔链路 + 主屏切换迁移全部通过**，
> 无光标碎片、拔屏无残留、自动接管符合记忆态语义、主屏切换无缝迁移。目标 1 结案。
> 环境：主屏 2880x1800@200% + 副屏 2560x1080@100%（智能模式，MPO 开启）。

> 目标 1（外接屏拼在主屏的任意方向/位置）的真机验证。历史回归只实测过「副屏在主屏右侧」；
> 逻辑层已有全方向单测矩阵（`CursorPositionMatrixTests`，见 docs/design/22 §5），
> 本清单把真机摆位补上。每个摆位跑完把结果追加到本节表格。

准备：外接屏用同一根线，按下面 6 种摆位在 Windows 显示设置里拖好位置（应用到保存）；
每次摆位后跑 `-Phase basic`，再人工核对三项观察点。智能/保守两种光标边界模式至少各跑一次右上斜角摆位。

| # | 摆位（显示设置里拖到） | 脚本 | 人工观察点 | 结果 |
|---|---|---|---|---|
| 1 | 副屏在主屏**左侧**（纵向居中对齐） | basic | ①主屏左缘无光标碎片；②左缘贴边差一个光标宽够不到（保守）/ 可到边缘（智能）；③窗口守卫不把主屏窗口误搬 | ✅ 通过 |
| 2 | 副屏在主屏**上方**（横向居中对齐） | basic | ①主屏上缘无碎片；②上缘可达性同上；③容器盖住副屏、鼠标不滑出主屏上缘 | ✅ 通过 |
| 3 | 副屏在主屏**下方**（横向居中对齐） | basic | 同上（下缘） | ✅ 通过 |
| 4 | 副屏**右上斜角**（只碰主屏右上角） | basic | ①右缘与上缘都无碎片（双接缝）；②右上角附近接管带无抖动/闪烁 | ✅ 通过 |
| 5 | 副屏在右侧但**只挨下半段**（部分相邻） | basic | 主屏右缘**上半段**光标能顶到屏幕边缘（分段放开），下半段有保护 | ✅ 通过 |
| 6 | 副屏在右侧、**副屏比主屏高**（上下都超出） | basic | 右缘全段有保护（带覆盖到主屏上下两端） | ✅ 通过 |

每个摆位额外跑一次热插拔链路（拔线 → 残留检查 → 插线 → 自动接管检查）：

- 拔线后**主屏上不得残留仪表盘/壁纸**（本次修复的核心验收点）；
- 插回后按设置自动接管（默认：拔前是接管态才恢复；勾选「插上副屏总是自动接管」则必恢复）；
- 托盘出现「副屏已断开 / 已自动接管」提示。

主屏切换迁移（可选，任一摆位下做一次）：接管进行中，在 Windows 显示设置里把外屏设为**主屏**
→ 应在约 1 秒内无缝迁移到新布局（容器到新副屏、光标裁到新主屏），不退出接管、不弹错误。
