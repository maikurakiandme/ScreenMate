# 视频壁纸解码管线选型

> ⚠️ **已退役（2026-12-12）**：视频壁纸功能已按用户要求**整体删除**（网页壁纸同批删除）。
> 本文件是当时的选型实测记录（页内 `<video>` + 系统硬解），保留决策历史，**不要照着实现**。
> **仍然有效的部分**：WebView2 `<video>` 解码管线的实测数据（将来若做视频类内容可参考）。

> 结论：**v1 用 WebView2 内的 `<video>` 背景层**（走 AMD/Intel/NVIDIA 的系统硬解），不引入独立解码进程。
> 实测：CPU 1.2%–1.5%，硬解已生效（`video codec` 引擎 ~22% @4K），呈现帧率 26.8–26.9 fps / 30 fps 源（即约 5% 丢帧，壁纸场景不可见），不新增进程、不新增 GPU 上下文。
> 「独立硬解进程（MF / libmpv）」降级为**备选**，仅在下面三种触发条件出现时启用：① 真副屏上掉帧不可接受；② 需要 Chromium 未开硬解的格式（HEVC/AV1）；③ 要求壁纸崩溃不影响仪表盘。

---

## 1. 候选与判定标准

| 候选 | 形态 | 判定标准 |
|---|---|---|
| A. WebView2 `<video>` | 仪表盘页内背景层，Chromium 硬解 | CPU / 内存 / GPU / 实际呈现帧率 / 实现复杂度 |
| B. 独立解码进程（MF 或 libmpv） | 子进程解码 → 纹理或窗口贴图 | 同上 + 崩溃隔离 + 编解码覆盖 |
| C. 网页壁纸（已有） | 同 A，用网页当壁纸 | 不参与本轮对比（已实现） |

## 2. 实测环境与方法

- 机器：本机笔电（RTX 4060 dGPU + AMD 780M iGPU，**屏幕由 iGPU 驱动**，dGPU 空闲）；
- 素材：`testsrc2`（高运动）H.264，1080p30 / 4K30，各跑 20s；
- 工具：`tools/VideoSpike`（WebView2 `<video>` 路线；独立解码用 `ffmpeg -hwaccel cuda -re` 做代理）+ `tools/VideoSpike/sample-gpu.ps1`（Windows「GPU Engine」性能计数器 + nvidia-smi）；
- 关键指标：**实际呈现帧率**用 `requestVideoFrameCallback` 计数（比 Chromium 自报 dropped 更能反映肉眼观感）。

## 3. 数据

| 路线 | 素材 | 管线 CPU | WebView2 进程树内存 | GPU | 呈现帧率 | 解码帧 / 丢弃 |
|---|---|---|---|---|---|---|
| **A** WebView2 `<video>` | 1080p30 | 1.2% | 356MB | iGPU VCN（`video codec` 引擎），dGPU 0% | 26.8 fps | 572 / 32 |
| **A** WebView2 `<video>` | 4K30 | 1.5% | 507MB | 同上，4K 时 `video codec` ≈ 22% | 26.9 fps | 569 / 28 |
| **A'** 窗口未聚焦 | 1080p30 | 1.2% | — | — | — | 572 / 38（未明显恶化） |
| **B** 独立进程 GPU 硬解（代理） | 4K30 | 0.7% | +402MB **显存**（CUDA 上下文） | dGPU 21.5% | n/a（代理不渲染） | 30fps 稳定 |

解读：

1. **A 路线确实在硬解**：`video codec` 引擎被点亮（AMD VCN），dGPU 全程 0% → 走 iGPU；CPU 只有 1.2%–1.5% 说明解码没落在 CPU 上。
2. **A 路线 ~5% 的丢帧对应 ~28fps 实际呈现**，30fps 源下肉眼基本无感；这是 Chromium 合成节奏导致的，壁纸场景可接受。
3. **B 路线 CPU 只低 0.5–0.8 个百分点，但要多付一个进程 + 一个 GPU 上下文**（ffmpeg/CUDA 代理额外 402MB 显存；MF/D3D11 会轻一些但仍是独立上下文），还要处理「独立画面如何与仪表盘合成」（窗口挖空或纹理贴图），实现量差一个数量级。
4. **窗口未聚焦（未激活）没有让 A 路线明显变差**（主屏实测）；副屏上的表现仍需真屏复核。

## 4. 决策与理由

**选 A（WebView2 `<video>` 背景层）**：

- 成本已经很低（CPU ~1.3%、显存增量 ~150MB、零新进程）；
- 与仪表盘同页合成：视频在最底层、插件覆盖其上，无需窗口挖空；
- 实现量：几十行 JS + 一点设置项；B 路线是几百行 + 进程管理 + IPC + 崩溃隔离。

**保留 B 作为备选**，触发条件（任一成立即切换/双轨）：

1. 在**真实副屏**上实测呈现帧率明显低于 30fps 或出现可见卡顿；
2. 需要 HEVC / AV1 等 WebView2 未开启硬解的格式（此时可用 MF 的系统解码器兜底）；
3. 产品要求「壁纸崩溃不影响仪表盘」。

**格式策略**（沿用调研 02 的结论）：v1 引导 **mp4/H.264**；其它格式做探测 → 不支持则提示用户转码，不静默软解。

**实现要点（写进 v1 规格）**：

- 视频层是仪表盘 DOM 的最底层（z-index 最低），插件层在其上；
- `<video muted loop playsinline>` + `object-fit: cover|contain`（跟随壁纸缩放设置）；
- 页面不可见时（`visibilitychange`）暂停播放，接管撤下时随容器一起停；
- 轮播切换时预加载下一段，避免黑屏。

## 5. 待验证（需要真副屏或虚拟显示器）

1. **副屏上的呈现帧率**：Chromium 对「非主屏 + 未激活窗口」是否节流 —— 这是 A 路线最大的未知项；
2. 4K 高码率（>40Mbps）下的显存占用与丢帧；
3. 视频层 + 多个插件同时刷新时的相互影响；
4. WebView2 各格式硬解可用性矩阵（H.264 / HEVC / VP9 / AV1），特别是「系统有 HEVC 解码器但 Chromium 未启用」的情况。

> 这四项与 `docs/research/03-headless-debugging.md` 的「待验证清单」可合并成一次真机回归。

### 5.1 真机复核结果（2026-11-18，第 1 项已结案）

- 实测：**副屏 2560x1080 + 30fps 素材 → 实际呈现 30.1fps**（满帧，无节流）。
  测量方式：页内 `requestVideoFrameCallback` 统计实际呈现帧数，宿主侧轮询读取（WebView2 的 `ExecuteScriptAsync`
  不 await Promise，见 docs/design/01「M12」）。
- 结论：**A 路线（页内 `<video>` 背景层）在真副屏上成立**，「真副屏掉帧不可接受」这个触发条件不成立。
- 剩余第 2–4 项（4K 高码率、多插件同时刷新、硬解格式矩阵）仍待验证，不阻塞 v1。

## 6. 备选方案对比（为什么不是别的）

| 方案 | 不选的原因 |
|---|---|
| libmpv | 编解码覆盖最广、GPU 渲染可控，但要引入二进制依赖（LGPL 注意事项）+ 独立进程 + 合成层；v1 用不上它的覆盖优势 |
| WPF `MediaPlayer` / WMP | **.NET 10 的 WPF 已移除 WMP 媒体栈**（`MediaPlayerElement` / `System.Windows.Media.MediaPlayer` 在 net10.0-windows 的 WPF 引用程序集里不存在），路线不可行 |
| WinRT `Windows.Media.Playback.MediaPlayer` | 能用，但需要 WinUI/XAML 宿主才能呈现到屏幕，与现有 WPF 容器不搭；且要单独管理一个 Surface |
| 桌面壁纸播放器（Wallpaper Engine 等） | 不是我们的实现目标 |

## 7. 参考

- WebView2 `<video>` 解码路径与 GPU 开销：<https://github.com/MicrosoftEdge/WebView2Feedback/issues/3751>
- Wallpaper Engine 视频壁纸性能说明（mp4/H.264 走硬解）：<https://help.wallpaperengine.io/en/videos/performance.html>
- 本轮实测脚本：`tools/VideoSpike/`（README 内含运行方式）
