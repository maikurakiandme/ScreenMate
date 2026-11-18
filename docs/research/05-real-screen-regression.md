# 05 真机回归记录（混合 DPI 环境）

> 结论先行：**2026-11-18 在有外接屏的环境跑完一轮真机回归，v1 主链路全通；发现 3 个真问题（1 个高优先级、2 个体验级），已修并复验。**
> 环境：主屏 2880x1800@200%（逻辑 1440x900）+ 副屏 2560x1080@100% @(2880,381) —— 混合 DPI，且副屏在主屏**右侧**（非下方）。
> 方法：脚本做「预言机」——显示器矩形、窗口矩形、z 序都由脚本独立枚举（EnumDisplayMonitors / EnumWindows），
> 不读 ScreenMate 自己的日志来证明自己；应用侧只作为被测对象。脚本见 `tools/regression/real-screen-regression.ps1`。

## 1. 回归清单与结果

脚本阶段（`.pi/generated-regression/phase-*.md` 为每次运行的报告）：

| 阶段 | 覆盖 | 结果 |
|---|---|---|
| `basic` | 接管启动 / 容器定位 / 仪表盘 / 壁纸（图片+视频）/ 数据桥 / 裁剪 / 窗口守卫 / 外部干扰 / 紧急恢复 / 容器撤下 | 18/18 通过 |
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

## 3. 顺带结案的遗留项

- `docs/research/04-video-decode-pipeline.md` 的「真副屏掉帧复核」→ 真机 30.1fps 满帧，页内 `<video>` 路线成立。
- `docs/research/03-headless-debugging.md` 的「待验证清单（裁剪边界 / 过界手势 / 窗口守卫 / 热插拔 / 混合 DPI）」→ 真机全部验证通过。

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
