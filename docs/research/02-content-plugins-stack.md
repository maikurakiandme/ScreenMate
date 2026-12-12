# 02 副屏内容、插件体系与技术栈（R2/R3/R4 调研报告）

> 状态：调研完成，**技术栈建议待用户确认**。承接 01 的双引擎决策与「纯展示为主 + 过界手势」决策。R2/R3/R4 互相咬合，合并成文。
> **2026-11-18 更新**：专业模式路线已作废（只做兼容模式）；技术栈已定为 **.NET 10 + WPF + WebView2**。
> 本文的「视频壁纸独立硬解管线」「插件沙箱后议」等保留项已被后续决策取代（视频改页内 `<video>`，见 04 文档）。

## 结论

1. **R2 副屏内容**：兼容模式的容器做成**单个全屏 WebView2「仪表盘页面」**——壁纸、图片、插件全部由它渲染（浏览器级表现力，硬件加速）；视频壁纸改为**仪表盘页内 `<video>` 背景层**（实测系统硬解生效，CPU 1.2%–1.5%，详见 04-video-decode-pipeline.md；独立硬解管线降为备选）。宿主第三方应用：兼容模式**真窗口搬运**（零开销），专业模式才需要窗口抓取贴图。
2. **R3 插件体系**：v1 插件 = **Web 模块（JS/HTML/CSS）**，形态照抄 MagicMirror² 的成熟设计：`Module.register()` + 区域布局 + 生命周期钩子；插件 API 不暴露引擎细节（呼应 01 的内容层解耦）。Rainmeter 式原生 DLL 插件不做进 v1（无沙箱、门槛高、生态可后补）。
3. **R4 技术栈**：建议 **.NET 8 + WPF + WebView2**。常驻内存最轻档（实测 WPF 74MB vs Tauri 142MB vs Electron 149MB）；WebView2 原生宿主；后续专业模式的 WinRT/D3D（Windows.Devices.Display.Core）从 .NET 走路径最顺。备选 Tauri，淘汰 Electron。
4. **内容/引擎架构抄 Sucrose/Lively 的成熟形态**：内容类型 → 渲染引擎映射、可独立子进程（崩溃隔离）、引擎可替换——正好实现 01 说的「引擎无关内容层」。

## R2 副屏承载内容

### 单 WebView2 仪表盘 vs 多实例

- 微软性能文档明确：每个 WebView2 控件自建浏览器/渲染/GPU 进程组，**实例越多资源占用越大**（[WebView2 performance best practices](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/performance)）。
- MagicMirror² 就是单窗口方案的实证：一个 Electron 窗口渲染全部模块，模块只是页面上的 DOM 区域（[架构](https://deepwiki.com/MagicMirrorOrg/MagicMirror/2-architecture)）。
- **结论**：副屏容器 = 一个 WebView2 实例渲染整个仪表盘页，插件是页内模块。视频壁纸也统一为页内背景层（`<video>`，最底层），不再拆独立层。
- 另一条官方注意点：不要对 WebView2 控件本身做动画/位移，会与合成不同步（[WinUI 性能指南](https://learn.microsoft.com/en-us/windows/apps/develop/performance/optimize-animations-and-media)）——容器固定全屏，天然规避。

### 壁纸与视频

- **视频壁纸性能先例**（Wallpaper Engine 官方文档/社区）：视频/场景类壁纸成本极低（走 GPU 硬解）；Web 类壁纸可能吃 CPU；WebM 常被 CPU 软解而 mp4/H.264 走硬解（[视频性能 FAQ](https://help.wallpaperengine.io/en/videos/performance.html)）。**结论：视频壁纸格式引导 mp4/H.264**。
- **解码管线（已实测重评，见 [04-video-decode-pipeline.md](../archive/04-video-decode-pipeline.md)）**：WebView2 的 `<video>` 走 VDAVideoDecoder 而非 Chrome 的 D3D11VideoDecoder，GPU 占用高约 1.5 倍（[WebView2Feedback #3751](https://github.com/MicrosoftEdge/WebView2Feedback/issues/3751)）；但实测（本机 AMD VCN 硬解）CPU 仅 1.2%–1.5%、呈现 ~28fps/30fps，且零新增进程 → **v1 直接用页内 `<video>`**，「独立硬解进程（MF/libmpv）」降为备选（真副屏掉帧 / HEVC·AV1 覆盖 / 崩溃隔离时才启用）。
- **Web 壁纸可做但要带节流策略**：帧率上限、全屏应用在前时暂停（Wallpaper Engine 的成熟做法，[性能设置](https://wallpaper-engine.wiki/guide/performance-settings/)）。v1 至少做「接管模式下后台不空转」的暂停策略。
- 图片轮播无特殊风险。

### 宿主第三方应用窗口

- **兼容模式**：把真窗口搬到副屏（`SetWindowPos` 去边框 + 移位 + 提升 z 序），零抓取开销、应用无感知。需要处理：与容器的 z 序关系（宿主窗口在容器之上）、守卫放行宿主窗口、「过界」解锁期间宿主窗口可操作。
- **专业模式**：应用窗口无法存在于 specialized 显示器（DWM 不管它），只能抓取贴图合成。抓取方式对比（[dotnet-window-capture](https://github.com/mika-f/dotnet-window-capture/)）：
  - **Windows.Graphics.Capture**（Win10 1803+）：按窗口抓，与 Desktop Duplication 同为 DWM 合成路径、性能相当（[Win32CaptureSample #48](https://github.com/robmikh/Win32CaptureSample/issues/48)）；注意源窗口移动时的合成延迟（[Microsoft Q&A](https://learn.microsoft.com/en-us/answers/questions/5629458/windows-graphics-capture-delay-on-source-window-mo)），以及高分辨率 iGPU 上的重渲染开销（[#44](https://github.com/robmikh/Win32CaptureSample/issues/44)）。
  - **DWM Thumbnail**：轻量，但有绘制层级缺陷（盖过目标窗口自身内容和子控件，[Microsoft Q&A](https://learn.microsoft.com/en-us/answers/questions/5966957/recommended-api-for-live-window-previews-with-cust-ui-overlays-in-a-win32-picker)），只适合简单预览。
  - **结论**：专业模式宿主 = WGC 抓取，进 v2 范围。

## R3 插件体系

### 两极先例

| | MagicMirror²（抄它） | Rainmeter（不抄，留观） |
|---|---|---|
| 插件形态 | JS/HTML/CSS 模块，`Module.register("name", {...})` | 原生 DLL（C++/C#），导出 Initialize/Reload/Update |
| 布局 | 配置文件指定模块 + 区域（top_bar / top_left / … / fullscreen_above） | skin 配置语言（measure + meter） |
| 生命周期 | init → start → getDom → updateDom | Initialize → Reload → Update |
| 门槛 | 极低（会写网页就能写插件） | 高（原生开发 + 版本管理纪律） |
| 安全 | 浏览器内运行，可沙箱 | 无沙箱，DLL 即进程权限 |
| 资料 | [模块开发文档](https://docs.magicmirror.builders/module-development/core-module-file.html) | [Plugin SDK](https://github.com/rainmeter/rainmeter-plugin-sdk)、[插件解剖](https://docs.rainmeter.net/developers/plugin/plugin-anatomy/) |

### v1 插件设计（草案，进 R3 细则）

- **形态**：Web 模块 = 一个 JS 入口（注册模块 + 生命周期）+ HTML/CSS；运行在仪表盘页内。
- **API 面**（不暴露引擎细节，兼容 01 的双引擎解耦）：
  - 布局：注册到区域/网格，支持尺寸档位；
  - 生命周期：`init / start / onShow / onHide / dispose`；
  - 数据桥：`window.chrome.webview.postMessage` 与宿主双向通信（系统信息、网络请求代理、定时刷新）；
  - 设置：模块声明配置项 schema，宿主渲染设置界面并持久化；
  - 输入（R6）：解锁期间的指针事件照常到达模块 DOM，插件 API 不需要专门设计输入。
- **沙箱取舍**：v1 默认「本地安装的模块 = 可信」，同页运行；iframe 隔离作为后续加固项（iframe 会阻碍模块与仪表盘布局的融合，MagicMirror 同样选择同页信任模型）。
- **分发**：v1 本地文件夹 / zip 导入；插件市场后议。
- **原生 DLL 插件**：不做进 v1。若未来需要（如硬件传感器），以「独立进程 + IPC 的 native 内容引擎」形式补（沿用 Sucrose 的引擎进程模式），而不是在主进程里加载 DLL。

## R4 技术栈

### 实测数据

同一小应用五框架对比（Windows 11）：**WPF 空载 74MB < Tauri 142MB ≈ Electron 149MB**；安装包 Tauri 1.05MB vs Electron 106MB（[benchmark](https://dawloom.com/blog/tauri-vs-electron-vs-wpf-benchmark/)）。Electron→Tauri 迁移案例：244MB→88MB（[dev.to](https://dev.to/haul/i-moved-two-electron-apps-to-tauri-the-installer-went-from-198mb-to-56mb-36ae)）。常驻托盘软件对空载内存敏感，这组数据基本决定胜负。

### 评估

| | .NET 8 + WPF + WebView2（**推荐**） | Tauri（备选） | Electron（淘汰） |
|---|---|---|---|
| 空载内存 | 74MB 档（最轻） | 142MB | 149MB |
| WebView2 插件生态 | ✅ 原生宿主 | ✅（本身基于 WebView2） | ✅（自带 Chromium，更重） |
| 托盘/单实例/自启 | ✅ WinForms NotifyIcon 等成熟做法 | ⚠️ 插件生态一般 | ✅ |
| 专业模式（WinRT Display Core + D3D） | ✅ Windows TFM 直调 WinRT，D3D 库成熟（Vortice 等） | ⚠️ Rust 侧 WinRT/D3D 互操作成本高 | — |
| 安装包 | 中（.NET 自包含约 60–80MB / 框架依赖更小） | 最小 | 106MB，不合常驻工具定位 |
| 维护者上手 | C# 对非程序员维护友好 | Rust 门槛高 | JS 门槛低但体量罚站 |

- **WebView2 运行时**：Win11 内置、Win10 大多预装；安装器需检测并引导安装（有官方引导流程）。
- WinUI3/MAUI：托盘、自启、打包成熟度低于 WPF，无必要增量，不选。

### 风险

- WebView2 进程数随实例增长——坚持单实例仪表盘架构；
- 视频壁纸解码路径见 R2（页内 `<video>` 背景层，选型实测见 04-video-decode-pipeline.md）；
- WPF + WebView2 混合 DPI（报告 01 待验证 #6）。

## v1 功能范围草图（供确认）

1. 托盘图标（左键切换接管/正常，右键菜单）+ 单实例 + 开机自启
2. 接管模式（兼容模式引擎）：ClipCursor + 看门狗 + 窗口守卫 + 副屏全屏 WebView2 容器
3. 副屏内容：视频/图片/网页壁纸 + 内置插件 2–3 个（时钟、日历、系统监控）
4. 宿主第三方应用窗口（真窗口搬运）
5. 「过界」手势（长按修饰键临时解锁光标）
6. 设置界面（常规 + 副屏布局与内容）
7. 插件加载（本地模块）+ 模块 API v1

## 待验证 / 开放问题

1. 4K 副屏 + 复杂 Web 壁纸时单 WebView2 仪表盘的渲染性能上限（spike）。
2. 视频壁纸解码管线的真副屏复核 → **已结案**：真副屏 30.1fps 满帧，A 路线成立（见 04 §5.1）；4K 高码率显存转为可选优化。
3. WPF 托盘细节与 WebView2 宿主的工程样板 → **已结案**：随 v1 脚手架完成（`src/ScreenMate.App`，托盘/容器/仪表盘宿主均已实测）。
4. 插件沙箱策略确认（v1 信任本地模型是否接受）→ **已确认接受**：v1 本地即信任，密钥侧已收紧；根治方案（iframe/独立 WebView2）列为开放第三方市场的前置条件（见 00 R8）。
5. 承接报告 01 的待验证清单（尤其 #3 Win11 Pro 开关、#4 合成器 spike）→ **已作废**：
   专业模式路线随「只支持一块外屏」决策整体放弃，两项不再跟进（2026-11-29 核对）。

## 参考资料

（正文已逐条内联；核心：）
- [WebView2 performance best practices](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/performance) / [WebView2Feedback #3751](https://github.com/MicrosoftEdge/WebView2Feedback/issues/3751)
- [MagicMirror² 模块文档](https://docs.magicmirror.builders/module-development/core-module-file.html) / [Rainmeter Plugin SDK](https://github.com/rainmeter/rainmeter-plugin-sdk)
- [Tauri vs Electron vs WPF benchmark](https://dawloom.com/blog/tauri-vs-electron-vs-wpf-benchmark/)
- [Sucrose Engine Comparison](https://github.com/Taiizor/Sucrose/wiki/Engine-Comparison) / [Lively Web Wallpapers](https://deepwiki.com/rocksdanister/lively/5.1-web-wallpapers)
