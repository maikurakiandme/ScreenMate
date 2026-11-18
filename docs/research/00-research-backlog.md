# 技术调研清单

> 结论先行。本文档是调研任务的 backlog，每项产出「结论 + 理由 + 备选对比」后，另建 `NN-主题.md` 记录详情（两位序号 + 英文主题，如 `01-single-screen-illusion.md`），并在此标记状态。
> 优先级：R1 是产品成立与否的关键，最先做；R2/R3 决定产品形态；R4/R5/R6 其后。

## R1 核心：如何让「其他软件只看到一个屏幕」【已确认 · 结论见 01-single-screen-illusion.md】

结论（已确认双引擎路线，详见报告）：

- 推荐**双引擎**：兼容模式（温和版：ClipCursor + 窗口守卫 + 置顶容器，v1，默认）+ 专业模式（Specialized Display + Windows.Devices.Display.Core 自定义合成器，v2，仅 Enterprise/工作站版系统）
- 全进程 API Hook **放弃**（被上述两路两头挤压）；显示拓扑摘除后自绘 = 死路（WDDM 不支持独立显示器）
- 原「待回答」已答：体验差距与开源参考见报告；API 差异=Specialized Display 有系统版本门槛；热插拔/睡眠恢复转入 spike 清单

遗留实测项（spike，见报告「待验证清单」）：ClipCursor 冲突面、topmost 竞争、**Win11 Home/Pro 是否有「Remove display from desktop」开关**（优先）、合成器基建工作量、热插拔恢复、混合 DPI、窗口抓取宿主性能

## R2 副屏承载内容的技术【已调研 · 结论见 02-content-plugins-stack.md】

- 结论：单 WebView2 仪表盘页渲染壁纸/图片/插件；视频壁纸独立硬解管线（MF/libmpv，绕开 `<video>`）；宿主应用兼容模式真窗口搬运、专业模式 WGC 抓取（v2）
- 遗留：视频解码管线选型实测（MF vs libmpv）→ **已完成，见 04-video-decode-pipeline.md：v1 用页内 `<video>` 背景层（实测硬解生效，CPU 1.2%–1.5%）**；**真副屏掉帧复核也已完成（30.1fps 满帧，结论：A 路线成立）**；剩余：4K+复杂壁纸的性能 spike、真副屏下 HEVC/AV1 格式矩阵

## R3 插件体系【已调研 · 结论见 02-content-plugins-stack.md】

- 结论：v1 插件 = Web 模块（JS/HTML/CSS），照 MagicMirror² 形态（Module.register + 区域布局 + 生命周期）；API 面：布局/生命周期/数据桥/设置 schema；v1 信任本地模块，iframe 沙箱后议；原生 DLL 插件不做进 v1（未来以独立进程引擎形式补）
- 遗留：插件 API 细则文档（进设计阶段）

## R4 技术栈与常驻形态【已确认 · .NET 10 + WPF + WebView2】

- 结论见 02：空载内存实测 WPF 74MB < Tauri 142MB ≈ Electron 149MB；已确认 .NET + WPF + WebView2（原定 .NET 8，因其 2026-11-10 EOL 经用户确认升级为 **.NET 10** / net10.0-windows），备选 Tauri，淘汰 Electron；WebView2 运行时检测引导
- 内容/引擎架构抄 Sucrose/Lively：内容类型→引擎映射 + 独立子进程崩溃隔离

## R5 交互细节【大部分已落地 · 实现记录见 docs/design/01】

- 切换接管模式的即时反馈：**已做**（托盘菜单勾选 + 气泡提示 + 托盘 tooltip 文案）
- 接管模式下的快捷键：**已做**（Ctrl+Alt+M 紧急恢复；按住 Alt 过界解锁光标）
- 多块副屏时的行为：拓扑枚举支持多副屏，选择器已实现（可手动改接管哪一块）；但**产品只做一块外屏，不做多副屏同时接管**（2026-11-18 用户确认）

## R6 副屏内容的鼠标交互【决策已定 · 纯展示为主 + 过界手势】

- 两条引擎路径都不天然支持副屏交互（兼容模式光标被裁剪；专业模式显示器不接收输入）
- **决策：纯展示为主 + 「过界」手势**（如长按修饰键临时解锁光标），完整交互不进 v1
- 实现细节待 R2/R3 阶段一并设计（手势键位、解锁期间守卫/裁剪行为、插件可点击控件的范围界定）

## R7 无外接屏时的开发调试【已调研 · 结论见 03-headless-debugging.md】

- 结论：**双轨制**——①应用内「开发模拟模式」（模拟副屏 + 容器窗口化预览 + 模拟插拔，零系统改动，已实现）；②虚拟显示器驱动（首选 Easy Virtual Display v0.2.0，内置 Parsec VDD，支持窗口内查看虚拟屏，需用户批准后安装）
- 遗留：装驱动后的真链路回归（裁剪边界、过界手势、窗口守卫、热插拔、混合 DPI）→ **未装驱动，改用真机回归完成（见 05-real-screen-regression.md）**；清单见 03 文档「待验证清单」


---
调研产出命名：两位序号 + 英文主题（kebab-case），如 `01-single-screen-illusion.md`；每篇结论先行。
