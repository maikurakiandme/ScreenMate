# 01 v1 架构设计

> 状态：**已确认**（含下方 5 个设计点的决议，见文末「设计决议」）。脚手架按本文落地，并同步 AGENTS.md 目录结构与验证命令。
> 依据：调研报告 01（兼容引擎优先）/ 02（内容、插件、技术栈）；已确认决策：**兼容模式先行**（专业模式路线后来作废）、纯展示为主+过界手势、**.NET 10 + WPF + WebView2**（net10.0-windows；原定 .NET 8 已于 2026-11-10 EOL，2026-11-17 用户确认升级）。

## v1 范围

> **2026-11-29 核对**：下表是 v1 设计当时的范围快照，现状有几处已变：
> 「不做」列的**布局拖拽编辑器**已在 v1.3.0 实现、v1.3.1 重做（design/13、14）；
> **专业模式（v2）**随「只支持一块外屏」决策整体作废，不再是路线备选；
> 内置插件已从 2–3 个扩到 **7 个**（+calendar、countdown、todo、weather、token-usage）；
> **插件市场 / 在线分发**确认不做。

| 做 | 不做（后续版本） |
|---|---|
| 托盘图标：左键切换接管/正常，右键菜单（设置/内容/退出） | 专业模式（v2，Specialized Display + 合成器）**→ 已作废** |
| 接管模式（兼容引擎）：光标裁剪 + 看门狗 + 窗口守卫 | 全进程 Hook（永久搁置） |
| 副屏全屏 WebView2 仪表盘容器 | 插件市场 / 在线分发 |
| 壁纸：图片轮播、网页；视频（管线 spike 后定，目标 v1 内） | 布局拖拽编辑器（v1 固定网格） |
| 内置插件 2–3 个（时钟、日历、系统监控） | 原生 DLL 插件 |
| 插件加载（本地目录/zip 导入）+ 插件 API v1 | 多副屏同时接管（**产品决策：只做一块外屏，不做**） |
| 宿主第三方应用窗口（真窗口搬运） | 指定应用的输入转发（解锁手势已覆盖基本操作） |
| 「过界」手势（长按修饰键解锁光标） | 云同步 |
| 设置界面（常规 / 副屏内容与布局 / 插件管理 / 快捷键） |  |

## 架构总览

```
┌──────────────────────────── ScreenMate.App（WPF 主进程）────────────────────────────┐
│                                                                                     │
│  TrayApp            TakeoverCore               ScreenContainer        SettingsStore │
│  托盘/单实例/自启    状态机·光标裁剪·看门狗       副屏全屏窗口            配置持久化    │
│       │                  │        窗口守卫·过界手势      │                           │
│       │                  └───────┬────────────┘          │                           │
│       │                          │ IDisplayEngine        │                           │
│       │              ┌───────────┴───────────┐           │                           │
│       │              CompatEngine (v1)       ProEngine (v2, stub)                    │
│       │              ClipCursor+置顶容器      Specialized Display+合成器              │
│       │                                          │                                   │
│  Dashboard（WebView2 仪表盘页，单实例）◄─────────┘（v2: 渲染到合成器表面）            │
│  ├─ 布局引擎（CSS 网格）                                                             │
│  ├─ 插件宿主（加载/生命周期/数据桥 ←→ ScreenMate.Plugins）                           │
│  └─ 内容层：壁纸图层（图片/网页/视频*）                                              │
│                                                                                     │
│  HostedAppManager（宿主应用窗口搬运与 z 序管理）                                    │
└─────────────────────────────────────────────────────────────────────────────────────┘
 * 视频壁纸 = 仪表盘页内最底层的 <video> 背景层（系统硬解），实测见 docs/research/04-video-decode-pipeline.md；
   「独立解码子进程」降为备选（真副屏掉帧 / 需要 HEVC·AV1 / 要求壁纸崩溃隔离时才启用）

外部进程：WebView2 自管 浏览器/渲染/GPU 进程组
```

### 解耦原则（双引擎的关键约束）

- **Dashboard 只面向「内容表面」编程**：v1 = 全屏 HWND（WebView2 宿主窗口），v2 = 合成器扫描输出的 D3D 表面（WebView2 composition 模式）。插件与布局代码零改动。
- `IDisplayEngine` 是唯一与显示器交互的边界：进入/退出接管、表面句柄、显示器事件。业务代码不直接调 ClipCursor/SetDisplayConfig。

## 模块职责

| 模块 | 项目 | 职责 |
|---|---|---|
| TrayApp | ScreenMate.App | 托盘图标（左键切换、右键菜单）、单实例互斥、开机自启注册、设置窗口 |
| TakeoverCore | ScreenMate.Core | 接管状态机；光标裁剪 + 看门狗（定时重申 + 低级鼠标钩子兜底）；窗口守卫；过界手势 |
| ScreenContainer | ScreenMate.App | 副屏全屏无边框置顶窗口；z 序管理（压过任务栏）；宿主窗口区域挖空 |
| Dashboard | frontend/ | 仪表盘页（HTML/JS/CSS）：布局引擎、插件宿主、壁纸图层 |
| ScreenMate.Plugins | ScreenMate.Plugins | 插件加载器、JS 桥（数据/设置/事件）、权限与生命周期 |
| ContentEngines | ScreenMate.Content | 图片轮播、网页壁纸、视频背景层（仪表盘页内 <video>，系统硬解）；内容类型→引擎映射（借 Sucrose 形态） |
| HostedAppManager | ScreenMate.Content | 宿主应用：选定、搬到副屏（去边框/定位/提 z 序）、守卫放行、退出还原 |
| SettingsStore | ScreenMate.Core | %APPDATA%\ScreenMate\settings.json + 插件设置；原子写入 |

## 接管状态机

```
        托盘左键/热键
 Normal ◄──────────────► TakeoverActive
   ▲                          │  ▲
   │ 显示器拔除/解锁失败       │  │ 显示器恢复
   ▼                          ▼  │
 TakeoverDegraded ──────────────┘
 （容器隐藏、裁剪解除，自动尝试恢复 N 次后回 Normal 并托盘提示）
```

- 进入接管：按序执行——确认副屏存在 → 容器上屏 → 启动看门狗 → 裁剪光标 → 守卫启动。
- 退出接管：逆序解除（先放裁剪、后撤容器，任何一步失败不阻塞其余）。
- 事件源：`WM_DISPLAYCHANGE` / `RegisterDisplayConfigNotification`（显示器拓扑）、电源事件（睡眠/唤醒）、看门狗失败计数。
- 崩溃安全：进程异常退出时 OS 自动释放 ClipCursor，无需驱动级兜底；重启后默认 Normal 态。

## 过界手势（R6 落地）

- **默认：按住 Alt（可配置）光标可越界到副屏；松开立即裁回主屏**。
- 解锁期间：守卫继续拦截非宿主窗口越界；宿主窗口与插件可正常接收指针事件；仪表盘进入 `inputMode=unlocked`，插件可感知。
- 热键「紧急恢复」（默认 Ctrl+Alt+M）：任何情况下强制回 Normal（防呆出口）。

## 目录结构（脚手架形态，确认后落地）

```
ScreenMate/
├── ScreenMate.slnx
├── AGENTS.md / README.md / docs/
├── src/
│   ├── ScreenMate.App/          # WPF 主程序：托盘、容器、设置窗口、App 组合根
│   ├── ScreenMate.Core/         # 状态机、光标、守卫、设置存储（无 UI 依赖，可单测）
│   ├── ScreenMate.Content/      # 内容引擎、宿主窗口管理
│   ├── ScreenMate.Plugins/      # 插件宿主、JS 桥
│   └── frontend/                # 仪表盘前端（HTML/JS/CSS + SDK + 内置壁纸资源）
├── plugins/                     # 内置插件（clock、calendar、sysmon）+ 示例模板
├── tests/
│   └── ScreenMate.Core.Tests/   # 状态机/守卫/设置 的单元测试
├── assets/                      # 托盘图标等
└── tools/                       # spike 脚本等（不随包分发）
```

- 用户侧目录：%APPDATA%\ScreenMate\（settings.json、plugin-settings\、user-plugins\）
- 随包内置插件从 plugins/ 复制到输出；用户插件读 user-plugins\

## 计划依赖（确认即授权引入）

| 包 | 用途 | 备注 |
|---|---|---|
| Microsoft.Web.WebView2 | 仪表盘宿主 | 核心（已引入 1.0.4314.35） |
| Velopack | 应用内自动更新（检查/下载/覆盖安装重启） | 已引入 1.2.161（见 docs/design/11-auto-update.md）；配套需全局工具 vpk（待授权安装） |
| Microsoft.Windows.SDK.NET.Ref / Windows TFM | WinRT（v2 Display Core 预留，v1 仅用 Win32 互操作） | .NET Windows TFM 自带 |
| Vortice.Windows（或等价 D3D 封装） | v2 合成器渲染 | **v1 不引**，仅记录 |
| xunit | 单元测试 | 测试项目 |

JSON 用 System.Text.Json、DI/日志优先用 BCL（Microsoft.Extensions.* 视需要最小引入）；不引 UI 框架以外的重型库。

## 验证计划（落地后填入 AGENTS.md「验证」小节）

- 构建：`dotnet build ScreenMate.sln`；测试：`dotnet test`
- 手动冒烟清单（每次发版前跑）：
  1. 托盘左键切换接管/正常，图标与气泡反馈正确；
  2. 接管后鼠标快速甩向副屏方向不越界；主屏全屏游戏内正常；
  3. Win+Shift+方向键移窗被守卫搬回；宿主窗口豁免；
  4. 按住 Alt 过界成功，松开裁回；Ctrl+Alt+M 紧急恢复有效；
  5. 拔插副屏 / 睡眠唤醒后状态正确（自动恢复或回退并提示）；
  6. 插件加载/卸载/设置生效；仪表盘 4K 输出无明显掉帧；
  7. 接管模式下杀掉进程，光标裁剪自动解除（防呆验证）。

## 风险与对应

| 风险 | 对应 |
|---|---|
| ClipCursor 被其他程序解除 | 看门狗（定时重申 + 低级钩子）；冒烟 #7 |
| 任务栏等 topmost 竞争 | ScreenContainer 周期性提 z 序；冒烟目测 |
| WebView2 视频解码 GPU 浪费 | 已实测：WebView2 <video> 走系统硬解（AMD VCN），CPU 1.2%–1.5%；真副屏复核 **30.1fps 满帧**（research/04）→ 页内 `<video>` 路线成立，独立解码进程降为备选 |
| 混合 DPI 渲染 | 已实测：真机回归（主屏 2880x1800@200% + 副屏 2560x1080@100%）通过，容器按物理像素定位 |
| 4K+复杂壁纸性能 | 单 WebView2 架构 + 帧率/暂停策略；**4K 高码率尚未实测**，属可选优化，不阻塞 v1（research/04 §5） |

## 设计决议（2026-07 用户确认）

1. 过界手势：**长按 Alt 解锁光标，松开裁回**（可配置修饰键；Ctrl+Alt+M 紧急恢复保留）
2. 布局：**固定 4 列自适应网格**，设置里调顺序/显隐；拖拽编辑推后
3. 插件信任模型：**本地即信任，v1 无沙箱**（iframe 加固后议）
4. 宿主第三方应用窗口：**保留在 v1**
5. 视频壁纸：**图片/网页先行、视频紧随**；解码管线已定：**仪表盘页内 <video> 背景层**（实测见 research/04），独立解码进程降为备选

## 实现进度（2026-11-17，M1 最小闭环已落地）

### 已实现的模块

| 模块 | 位置 | 状态 |
|---|---|---|
| 组合根 / 单实例 / 托盘 / 紧急热键 | `src/ScreenMate.App/App.xaml.cs`、`Tray/`、`Hosting/HotkeyService.cs` | 完成 |
| 接管编排（状态机 + 引擎 + 看门狗 + 守卫） | `src/ScreenMate.Core/Takeover/TakeoverController.cs` | 完成 |
| 兼容引擎（裁剪 + 置顶容器） | `src/ScreenMate.Core/Takeover/CompatDisplayEngine.cs` | 完成 |
| 窗口守卫（越界窗口搬回主屏） | `src/ScreenMate.Core/Takeover/WindowGuard.cs` | 完成 |
| 显示器拓扑（Win32 枚举） | `src/ScreenMate.App/Interop/Win32DisplayTopology.cs` | 完成 |
| 副屏容器（WebView2 仪表盘） | `src/ScreenMate.App/Windows/ScreenContainerWindow.xaml`、`Hosting/DashboardHost.cs` | 完成 |
| 插件加载 / 插件设置 | `src/ScreenMate.Plugins/` | 完成 |
| 数据桥（time/system/settings/log） | `src/ScreenMate.App/Hosting/BridgeDispatcher.cs` | 完成（部分方法） |
| 设置窗口（列数 / 手势键 / 紧急热键） | `src/ScreenMate.App/SettingsWindow.xaml` | 完成 |

### 关键实现决策（实测得出，与上文不同的地方）

- **进程必须 Per-Monitor V2 DPI 感知**（`src/ScreenMate.App/app.manifest`）。
  默认的 System-aware 模式下，Win32 对副屏的坐标会被 DPI 虚拟化（本机实测副屏 2560x1080 被报成 5120x2160），
  导致容器被放到屏幕外、副屏全黑。清单加上后，坐标与物理像素一致。
- **所有屏幕坐标一律用物理像素**，不走 WPF 的 DIP：`IDisplayTopology` 返回物理矩形，
  容器用 `SetWindowPos` 直接按像素定位，避免混合 DPI 换算误差。
- **窗口守卫搬移算法**：目标位置 = 主屏原点 + 窗口相对副屏左边缘的偏移，钳制回主屏范围；
  容器窗口（自己进程）不搬。
- **看门狗**：1s 重申 `ClipCursor`；窗口守卫：500ms 扫描一次可见顶层窗口。
- **仪表盘服务方式**：WebView2 虚拟主机 `screenmate.local` → 随包 `web\`，
  `screenmate.user.local` → `%APPDATA%\ScreenMate\user-plugins\`；插件清单在文档创建时注入。
- **CLI 开关**：`ScreenMate.App.exe --takeover` 启动即进入接管（自测与开机自启用）。

### 已实测通过（2026-11-17，本机：主屏 2880x1800@200%，副屏 2560x1080@100%）

1. 托盘启动、单实例互斥；
2. 接管后容器窗口精确覆盖副屏 (2880,381)-(5440,1461)；
3. 仪表盘加载成功，自检 `plugins=1`、时钟插件实时走字；
4. 光标裁剪生效：尝试移到副屏被拉回主屏；退出接管后释放；
5. 窗口守卫：手动把窗口移到副屏，0.5s 内被搬回主屏 (3200→320)；
6. 紧急恢复热键 Ctrl+Alt+M：成功回到正常模式并释放裁剪。

### 当时的「下一批」→ 现状（截至 v1.3.3）

宿主第三方应用窗口（真窗口搬运）、网页壁纸、插件导入（目录/zip）与排序、多副屏支持、布局拖拽编辑。
这五项**后续全部落地或已明确决策**：

- 宿主第三方应用窗口搬运：v1.3.0 完成（design/09、design/10）；
- 网页壁纸：v1 完成（design/06）；
- 插件导入（目录/zip）与排序：v1 完成（design/03、design/04）；
- 多副屏：选择器已实现，但「多副屏同时接管」**明确不做**（2026-11-18 用户确认：产品形态 = 主屏 + 一块副屏）；
- 布局拖拽编辑：v1.3.0 首次实现，v1.3.1 重做为「拖拽遮罩 + 指针捕获」（design/13、14）。

---

## 实现进度（2026-11-17，M2：过界手势 + 插件管理 + 壁纸层 + 开机自启）

### 新增模块

| 能力 | 位置 | 说明 |
|---|---|---|
| 过界手势 | `Core/Takeover/InputModeWatcher.cs`、`CompatDisplayEngine.SetCursorClipSuspended` | 轮询 Alt（30ms）检测按下/抬起边沿；解锁期间挂起光标裁剪并停看门狗重申，松开立即裁回 |
| 紧急热键双保险 | `Core/Takeover/HotkeyGesture.cs`、`HotkeyWatcher.cs`、`App/Hosting/HotkeyService.cs` | 系统热键注册（RegisterHotKey）+ 按键轮询兜底；实测系统热键在合成输入下不派发，轮询兜底生效 |
| 壁纸内容层 | `Content/WallpaperCatalog.cs`、`App/Hosting/WallpaperHost.cs` | 单图 / 单视频 / 文件夹轮播（顺序或随机）、间隔与填充方式；素材经虚拟主机 `screenmate.wall.local` 提供；视频为页内 `<video>` 背景层（mp4/webm/m4v） |
| 插件管理 | `App/SettingsWindow.xaml`（插件页签）、`Plugins/PluginLoader.cs` | 启用/禁用开关、按 manifest.settings 生成设置表单、值写入插件设置存储 |
| 开机自启 | `Core/Startup/StartupService.cs` | HKCU Run 项，用户级、默认关；设置里开关 |
| 权限校验 | `App/Hosting/BridgeDispatcher.cs` | 桥方法按插件声明的权限校验（time / system-stats / net） |
| 内置插件 | `plugins/sysmon/` | 系统监控（走数据桥 system.stats） |

### 实现约束（踩坑记录，务必遵守）

- **WebView2 的 CoreWebView2 只能在 UI 线程使用**：壁纸轮播、设置回调等后台线程推事件必须切回 UI 线程，
  否则抛 COM 线程异常直接崩进程（已用 `Dispatcher.InvokeAsync` 统一处理）。
- **插件脚本必须 IIFE 包裹**：多个插件脚本共用同一全局作用域，顶层 `let/const` 同名会导致后加载的脚本整体解析失败
  （已把 clock / sysmon 改成 IIFE，并写进插件规范）。
- **插件清单走文件而非注入**：宿主把清单写到 `%APPDATA%\ScreenMate\web-data\plugins.json`，
  页面用 fetch 读取（虚拟主机 `screenmate.data.local`，允许跨域）→ 启用/禁用变化后重写文件即可，无需重启 WebView2。
- **息屏/睡眠恢复**：处理 `WM_POWERBROADCAST/PBT_APMRESUMEAUTOMATIC` → 重新枚举显示器、重新定位容器、重申光标裁剪。

### 实测通过（2026-11-17 夜）

1. 过界手势：接管中移到副屏被裁到主屏边缘 (2879,700)；按住 Alt 后可到 (3200,700)；松开立即裁回；
2. 壁纸：2 张图按 10s 轮播，页面背景层随之切换（自检脚本回读 background-image 确认）；
3. 插件管理：禁用 clock → 清单里插件数变 0；改插件设置（12/24 小时制）→ 时钟显示随之变化；
4. 数据桥：系统监控插件拿到 CPU/内存（权限校验通过）；
5. 紧急恢复：Ctrl+Alt+M 回正常模式并释放光标裁剪；
6. 开机自启：注册表读写有单测覆盖（测试用独立子键，不碰真实 Run 项）。

### 实现进度（2026-11-18：开发模拟模式 + 视频壁纸）

| 能力 | 位置 | 说明 |
|---|---|---|
| 开发模拟副屏 | `Core/Display/SimulatedDisplayTopology.cs`、`App/Windows/ScreenContainerWindow.xaml.cs` | `--dev-sim` 注入一块假副屏（主屏右侧 1920x1080），容器切窗口化预览摆主屏；托盘「开发：模拟副屏」可随时插拔；`--dev-preview` 只开预览窗。方案见 docs/research/03-headless-debugging.md |
| 视频壁纸 | `Content/WallpaperCatalog.cs`、`frontend/js/dashboard.js` | 素材支持 mp4/webm/m4v；页面在壁纸层挂 `<video>`（muted/loop/playsinline，object-fit 跟随填充设置）；自检脚本回读 `video:playing:Ns` |
| 解码管线选型 | `docs/research/04-video-decode-pipeline.md`、`tools/VideoSpike/` | 实测：WebView2 `<video>` 走系统硬解（AMD VCN），CPU 1.2%–1.5%，呈现 ~28fps/30fps → v1 用页内 `<video>`，独立解码进程降为备选 |

实测通过（2026-11-18，开发预览环境）：

1. `--dev-sim --takeover`：接管以模拟副屏 2880,0 1920x1080 启用，容器 1:1 预览摆在主屏中央，仪表盘与插件可交互；
2. 视频壁纸：自检回读 `wallpaper:video:playing:2s`，截图确认测试图在背景层播放、时钟插件叠加其上；
3. 模拟插拔：单测覆盖「拔屏→降级→插屏→自动恢复」全链路；
4. 掉帧与 GPU：4K 素材下 Chromium 掉帧约 5%（呈现 ~28fps），硬解确认（GPU Engine `video codec` ≈22%，dGPU 0%）。

### 实现进度（2026-11-18：M4 插件导入 / 排序 / 卸载）

| 能力 | 位置 | 说明 |
|---|---|---|
| 插件导入（zip / 目录） | `Plugins/PluginInstaller.cs` | 解包→校验 manifest（apiVersion、id 字符集、入口文件存在）→ 同名拒绝 → 同卷改名装入 `user-plugins\<id>\`；防 Zip Slip、文件数 ≤500、体积 ≤64MB |
| 插件卸载 | `Plugins/PluginInstaller.cs`、`Plugins/PluginService.cs` | 删插件目录 + 该插件设置文件 + 清理禁用/顺序列表；内置插件不可卸载（按钮置灰）；界面二次确认 |
| 插件排序 | `Core/Settings/AppSettings.cs`（`PluginOrder`）、`Plugins/PluginLoader.cs` | 顺序存 settings.json；清单按此序写出 → 页面按清单顺序排 DOM，即时生效；设置页用上移/下移按钮（不做拖拽） |
| 导入入口 | `App/SettingsWindow.xaml`（插件页）、`App/Tray/TrayIconController.cs` | 设置页「导入插件（zip）…」「从目录安装…」；托盘右键「导入插件…」 |
| 编排层下沉 | `Plugins/PluginService.cs` | 安装/卸载/排序 + 持久化 + 写清单 + 重载仪表盘，不依赖 UI → 可单测 |

实测通过（2026-11-18，开发预览环境 + 单测 75 项）：

1. zip 安装、目录安装、包内多一层目录、含多个插件包、同名重复、apiVersion 不匹配、入口缺失——单测逐项覆盖；
2. 路径穿越包（`../escaped.txt`）被整包拒绝，包外未落文件；
3. 排序真机验证：settings.json 的 `PluginOrder=["demo-test","clock","sysmon"]` → 日志「已加载插件 3 个：demo-test, clock, sysmon」，plugins.json 顺序一致，页面自检 `plugins=3`；
4. 卸载链路：删目录 + 删插件设置 + 清理顺序/禁用列表，单测覆盖。

未做（v1 不做）：拖拽排序、插件市场/在线安装、版本更新与依赖、插件签名校验。

### 实现进度（2026-11-18：M5 插件生态）

| 能力 | 位置 | 说明 |
|---|---|---|
| net.fetch 桥 | `Core/Net/NetProxy.cs`、`Core/Bridge/BridgeDispatcher.cs` | 受控网络代理：仅 http/https、URL 不带凭据、默认拒内网、超时≤30s、响应≤2MB、全局开关 + `net` 权限校验 |
| 内置插件扩充 | `plugins/calendar|countdown|todo|weather/` | 内置插件 2 → 6：月历、倒数日、待办、天气 |
| 插件模板 | `templates/plugin-template/` | 随包输出到 `templates\`，设置页「打开模板目录」按钮直接打开 |
| 写法文档 | `docs/design/02-plugin-api-v1.md` | 新增「5 分钟写出你的第一个插件」（四步 + 三条硬规矩） |
| 分层整理 | `Core/Bridge/BridgeDispatcher.cs` | 数据桥下沉到 Core（无 UI 依赖）+ 支持异步桥方法 → 可单测 |

实测通过（2026-11-18，开发预览环境 + 单测 98 项）：

1. 6 个内置插件全部加载，月历自检 `calendarCells=30`，倒数日未配置时显示占位提示；
2. 页面 → 宿主数据桥往返：`settings.get` 返回 `{"state":"ok"}`，待办/倒数日/天气的设置链路可用；
3. `net.fetch` 实测发出地理编码请求并拿到 200；
4. **本机网络出口到 `api.open-meteo.com`（OVH IP 51.81.167.44）不可达** → 天气插件走降级路径（占位/上次缓存）。属网络出口限制，非代码问题；已做缓存与优雅降级。

### 实现进度（2026-11-18：M6 副屏场景）

| 能力 | 位置 | 说明 |
|---|---|---|
| 场景模型与应用语义 | `Core/Settings/Scene.cs` | 场景 = 显示哪些插件（白名单 + 顺序）+ 壁纸 + 列数；ApplyTo 纯逻辑可单测（方案见 docs/design/05-dashboard-scenes.md） |
| 一键切换 | `App/App.xaml.cs`（`ApplyScene`） | 快照写回设置 → 走既有 ApplySettings（壁纸重载 + 清单重写 + 仪表盘重载） |
| 托盘「场景」子菜单 | `App/Tray/TrayIconController.cs` | 每次打开菜单重建，永远反映最新列表；勾选当前场景；点击即切换 |
| 场景管理 | `App/SettingsWindow.xaml`（「场景」页签） | 从当前设置创建 / 更新为当前设置 / 重命名 / 删除 / 应用 |
| CLI | `--scene <名称或id>` | 开机自启参数、桌面快捷方式按场景拉起；放在接管之前（先切内容再上屏） |

实测通过（2026-11-18，开发预览环境 + 单测 105 项）：

1. `--dev-preview --scene 专注` → 日志「已切换场景：专注（插件 countdown, clock）」，白名单生效：6 个插件只加载 2 个，其余自动禁用；
2. 状态落盘正确：ActiveSceneId / DisabledPlugins（白名单取反）/ PluginOrder 与场景一致；
3. Scene.ApplyTo 单测覆盖：字段快照、白名单禁用、顺序保持、已卸载插件跳过、重复/空 id 忽略、ActiveSceneId 标记。

本轮不做（记录理由）：定时自动切换（按时间段，需要调度设计）、场景热键、每场景独立的插件配置值（插件设置是全局的，按场景隔离需要另一套存储，后议）。

### 实现进度（2026-11-18：M7 网页壁纸）

| 能力 | 位置 | 说明 |
|---|---|---|
| 素材判定 | `Content/WallpaperCatalog.cs` | `http(s)://` → Web（多个地址空白分隔，按轮播切换）；本地 `.html/.htm` → Web；文件夹轮播含网页 |
| 推送 | `App/Hosting/WallpaperHost.cs` | `kind="web"` 推页面 URL（远程直用、本地走虚拟主机） |
| 壁纸层 | `frontend/js/dashboard.js`、`css/dashboard.css` | 页内 `<iframe>` 背景层；锁定态 pointer-events:none，解锁可交互；`.grid` 空白区穿透点击 |
| 设置界面 | `App/SettingsWindow.xaml.cs` | 过滤器加网页文件；提示文案区分网页壁纸 + 嵌入/混合内容限制说明 |

方案与取舍见 docs/design/06-web-wallpaper.md（**iframe 单窗口方案**，否决双窗口分层：WPF layered 透明窗口不渲染 HwndHost/WebView2）。
实测通过（2026-11-18）：动画 html 壁纸铺底 + 6 插件卡片叠加渲染（窗口截图确认）；5s 轮播 wall1→wall2；自检 `wallpaper: web:…`；单测 110 项。

### 实现进度（2026-11-18：M8 场景定时自动切换）

| 能力 | 位置 | 说明 |
|---|---|---|
| 规则模型 + 调度纯逻辑 | `Core/Settings/SceneSchedule.cs`（`SceneScheduler`） | 规则 = 时间点 + 星期 + 目标场景 + 启停；触发语义 = 「今天已到点的最新启用规则」变化时切换 |
| 轮询与执行 | `App/App.xaml.cs`（`CheckSchedule` + 20s timer） | 启动补触发（错过的时间点）；应用场景切 UI 线程（HwndSource 要消息泵） |
| 手动优先语义 | `App/App.xaml.cs`（`SyncScheduleTrigger`） | 手动切场景/保存设置 = 用户意图：快照触发键，下一个规则时间点前不抢回；触发键持久化（重启不重复触发） |
| 规则管理 | `App/SettingsWindow.xaml`（「定时」页签） | 列表 + 时间/场景/星期（7 勾选框，空 = 每天）/启用；添加/更新/删除 |

实测通过（2026-11-18）：规则 12:12 触发 → 12:12:10 切「专注」（白名单生效）；触发后 130s 无重复触发；单测 117 项。

### 实现进度（2026-11-18：M9 产品化收尾）

| 能力 | 位置 | 说明 |
|---|---|---|
| 首次运行引导 | `App/Windows/WelcomeWindow.xaml(.cs)` | 无 settings.json = 全新安装 → 欢迎窗（三句要点 + 打开设置/开始使用） |
| 错误提示人话 | `App/App.xaml.cs`、`Core/Takeover/TakeoverController.cs`（`LastError`） | 紧急热键失败→托盘气球（安全相关必见）；WebView2 缺失→弹窗带官方下载地址（只弹一次）；接管失败带原因 |
| 日志易查 | `App/Tray/TrayIconController.cs` | 托盘右键「打开日志目录」一步直达 |
| 设置保存容错 | `App/SettingsWindow.xaml.cs` | 磁盘/权限失败弹窗带原因与日志目录，不再打穿窗口 |
| 本地打包 | `tools/pack.ps1` | 自包含 win-x64 → `dist\ScreenMate\` + zip（约 71MB）；只产本地产物，不自动分发 |

实测通过（2026-11-18）：首次运行欢迎窗截图确认；打包版独立运行冒烟全绿；单测 117 项。备注：含中文的 .ps1 必须 UTF-8 with BOM。

### 实现进度（2026-11-19：M10 宿主应用窗口搬运 + M11 副屏选择器）

方案见 docs/design/09-multi-display-and-hosted-app.md。

| 能力 | 位置 | 说明 |
|---|---|---|
| 显示器身份 | `Core/Display/DisplayInfo.cs`、`App/Interop/Win32DisplayTopology.cs` | 每块屏带 id（Win32 设备名 `\\.\\DISPLAY2`）+ 友好描述（显示器型号）；`IDisplayTopology.SecondaryScreens` 改为 `IReadOnlyList<DisplayInfo>` |
| 副屏选择器 | `Core/Display/SecondaryScreenProvider.cs` | 按 id 记忆选择；id 不存在（拔屏）→ 回退第一块并告警；`TakeoverController` 改依赖它，不再硬编码 `SecondaryScreens[0]` |
| 设置项 | `Core/Settings/AppSettings.cs` | `SecondaryScreenId`（空 = 自动）+ `HostedApp`（启用/进程名/标题/摆放） |
| 宿主应用管理器 | `Content/Hosting/HostedAppManager.cs` | 选窗（进程名→标题→可见→面积最大）、目标矩形计算、Attach/Detach、守卫豁免判定；纯逻辑可单测 |
| Win32 实现 | `App/Interop/Win32HostedWindowService.cs` | 枚举窗口（含进程名/标题）、移动、置顶、`GetWindowPlacement` 记录与还原（含 topmost 层还原） |
| 守卫豁免 | `Core/Takeover/WindowGuard.cs` | 构造函数加 `exempt` 谓词：托管中的窗口不被搬回主屏 |
| 设置界面 | `App/SettingsWindow.xaml`（「副屏」页签） | 副屏下拉选择 + 刷新；宿主应用开关 / 「捕获当前窗口」/ 标题片段 / 摆放位置 |
| 托盘快捷切换 | `App/Tray/TrayIconController.cs` | 多于一块副屏时出现「接管副屏」子菜单，勾选当前项 |
| dev-sim 多屏 | `Core/Display/SimulatedDisplayTopology.cs` | `SetSimulation(enabled, count)` 可模拟 N 块副屏；CLI `--dev-sim [n]` |

实测通过（2026-11-19，开发模拟环境，本机仅一块物理屏 1440x900；单测 139 项）：

1. **副屏选择器**：`--dev-sim 2` 模拟两块副屏 → 日志列出 SIMULATED-1 / SIMULATED-2；`SecondaryScreenId=SIMULATED-2` → 接管日志「接管已启用：副屏 模拟副屏 2（4800,0 1920x1080）」，容器预览窗标题同步显示 @ 4800,0；
2. **拔屏回退**：只模拟 1 块但仍选 SIMULATED-2 → 日志「选中的副屏已不可用，回退到：模拟副屏 1」并继续接管（不报错、不阻断）；
3. **宿主应用托管**：捕获 Notepad → 接管后日志「已托管窗口「notepad - Notepad」（Notepad）」；实测窗口物理矩形 = 预览区左半屏（虚拟 240,180 480x540，与计算值完全一致），z 序在容器之上（截图确认）；
4. **还原**：紧急恢复热键 Ctrl+Alt+M → 日志「已把托管窗口还原到原位置」；实测窗口回到 25,25 1080x621 原位、topmost=False（z 序层已退出，不会永久压在最前）；
5. **托管 + 多副屏同时开**：`--dev-sim 2` + 宿主应用启用 → 托管与选屏互不干扰。

本轮明确不做（记录理由）：多副屏同时接管（**2026-11-18 用户确认：产品形态就是「主屏 + 一块副屏」，此项不做**，原 v2 计划作废）、宿主窗口去边框/最大化、托管应用的输入转发（靠既有长按 Alt 过界手势解决）、托管窗口拖拽调整大小。

### 实现进度（2026-11-18：M12 真机回归 + 接管健壮性）

方案见 docs/design/10-takeover-robustness.md；回归记录见 docs/research/05-real-screen-regression.md。

| 能力 | 位置 | 说明 |
|---|---|---|
| 真机回归脚本 | `tools/regression/real-screen-regression.ps1` | 独立枚举显示器/窗口/光标裁剪做「预言机」，分 basic / hosted / hotplug / zorder 四类阶段，报告落 `.pi/generated-regression/` |
| 跨 DPI 搬运修正 | `App/Interop/Win32HostedWindowService.cs`、`Win32WindowMover.cs` | 托管窗口：两段式（先移后改尺寸）+ 还原时精确放回；窗口守卫：只挪位置不动尺寸；修掉混合 DPI 下尺寸减半/翻倍 |
| 裁剪自检 | `Core/Takeover/ICursorClipper.cs`、`CompatDisplayEngine.cs`、`App/Interop/Win32CursorClipper.cs` | 回读 GetClipCursor 发现被外部改写/解除 → 自动恢复 + 日志 + 一次性托盘提示 |
| 看门狗提速 | `Core/Takeover/TakeoverController.cs` | 1s → 250ms；真机实测光标越界暴露窗口 0.9s → 0.26s |
| 容器 z 序守护 | `App/Windows/ScreenContainerWindow.xaml.cs`、`App/App.xaml.cs` | 3s 一轮，只在真被盖住时重新置顶；重新置顶后把托管窗口再提一次 |
| 视频帧率自检 | `App/Hosting/DashboardHost.cs` | 页内 requestVideoFrameCallback 统计实际呈现帧率（宿主侧轮询读取，因 ExecuteScriptAsync 不 await Promise） |

真机实测通过（混合 DPI：主 2880x1800@200% + 副 2560x1080@100%）：

1. 容器精确覆盖副屏 2880,381 2560x1080（物理像素相等）；
2. 仪表盘 6 插件 / 时钟走字 / 数据桥往返 / 图片壁纸 / 视频壁纸播放 + 30.1fps 满帧；
3. 光标裁剪回读 == 主屏矩形；外部解除后 0.26s 内恢复；
4. 窗口守卫把越界窗口搬回主屏且不改尺寸（800x600 保持）；
5. 宿主窗口托管尺寸 1280x1080 精确、还原 2160x1242 精确、topmost 层正确退出；
6. 拔线 → 降级（裁剪释放 + 容器撤下）→ 插线 → 自动恢复接管（容器像素级复位）；
7. 无标题置顶窗盖住副屏 → 容器 3s 内自己回到最上层。

单测 147 项全过。

### 实现进度（2026-11-18：M13 副屏交互去误触）

| 能力 | 位置 | 说明 |
|---|---|---|
| 鼠标按住时不裁回 | `Core/Takeover/InputModeWatcher.cs`、`App/Interop/KeyboardState.cs`、`App/App.xaml.cs` | 修饰键抬起时先看鼠标状态：按着就推迟裁回，等松开鼠标再裁（防「点击落到主屏」） |
| 拦掉 Alt+点击 | `frontend/js/dashboard.js` | 页面捕获阶段拦 alt+click（Chromium 会当“下载链接”）；网页壁纸 iframe 加 `sandbox`（不带 allow-downloads） |

方案与实测见 docs/research/05-real-screen-regression.md「P4」。

真机实测通过：鼠标按住时松开 Alt → 光标留在副屏 (3180,581)；松开鼠标 → 裁回主屏 (2879,581)；
网页壁纸在 sandbox 下正常渲染。单测 149 项全过。

### 实现进度（2026-11-18：M14 发布收尾）

| 能力 | 位置 | 说明 |
|---|---|---|
| 两态托盘图标 | `tools/gen-tray-icon.ps1`、`assets/tray.ico`、`assets/tray-active.ico` | 正常态 = 空心石板灰主屏；接管态 = 实心亮蓝主屏 + 白描边。手工拼多尺寸 ICO（16/20/24/32/48/64），图像数据用 DIB 而非 PNG（GDI+ 的 Icon.ToBitmap 不认 PNG-in-ICO） |
| 图标切换 | `App/Tray/TrayIconController.cs` | 接管状态变化时切图标 |
| 使用说明 | `README.md` | 重写为面向使用者：快速开始、托盘/手势/副屏内容/插件/场景、常见问题 FAQ、卸载方式；含真机实拍图 |
| 打包打磨 | `tools/pack.ps1` | 产物自带使用说明；检测 WebView2 运行时（缺失给下载链接）；输出 SHA256；打包后自动自检（启动产物 → 日志出现「接管已启用」+「仪表盘自检」→ 关掉） |
| 回归可指向发布版 | `tools/regression/real-screen-regression.ps1`（`-Exe`） | 同一套清单可跑 Debug 产物，也可跑 `dist\ScreenMate\ScreenMate.App.exe` |
| 守卫判定修正 | `Core/Display/ScreenRect.cs`、`Core/Takeover/WindowGuard.cs`、`App/Interop/Win32WindowEnumerator.cs` | 判定改为「重叠面积过半」；排除桌面/任务栏等外壳窗口（原先每 500ms 搬一次桌面） |
| 帧率探针稳健化 | `App/Hosting/DashboardHost.cs` | 等视频真的开始播再测；连测 3 轮取最好一轮 |

发布版产物回归：basic 19/19、hosted 7/7、zorder 4/4、interact 7/7 全过；单测 152 项全过。

### 实现进度（2026-11-28：M15 Token Plan 用量插件）

| 能力 | 位置 | 说明 |
|---|---|---|
| 密钥存储 | `Core/Secrets/SecretStore.cs`、`SecretProtector.cs` | DPAPI（CurrentUser）加密，落 `%APPDATA%\ScreenMate\secrets\<pluginId>.json`；只有密文，明文不进日志/不进插件 JS/不进 plugin-settings |
| manifest 扩展 | `Plugins/PluginManifest.cs` | 新增 `secrets[]`（key / label / consoleUrls / probeUrl / hosts）；`PluginDescriptor` 带出密钥声明 |
| 密钥桥 | `App/App.xaml.cs` | `secrets.list`（只回元数据）、`net.fetchSecret`（宿主带密钥发请求）；约束：仅内置插件 + 域名白名单 + 必须 https |
| 设置界面 | `App/SettingsWindow.xaml.cs` | 掩码输入 + 显示/隐藏 + 打开控制台 + 测试连接 + 清除；保存时写 DPAPI 密文（留空 = 不改动） |
| 内置插件 | `plugins/token-usage/` | 单插件多 provider 分块：MiniMax（M Plan 5h/周两个窗口）+ MiMo（Token Plan 月度 Credits）；用量条用官方主题色；带倒计时与剩余 <10% 预警徽标 |
| 内置 id 保留 | `Plugins/PluginInstaller.cs` | 用户插件不得与内置插件同名（防止顶掉内置插件的密钥声明与设置） |

实测：单测 187 项全过；`--dev-preview` 加载 7 个插件，token-usage 自检文本正确；
假 Key 走通「保存 → DPAPI 落盘（文件内无明文）→ 插件 `net.fetchSecret` → 宿主带密钥请求 → 业务错误正确翻译」全链路。

详见 docs/design/12-token-usage-plugin.md。

**v1.1.0 已公开发布**（2026-11-28）：Release `v1.1.0` 四件套已上传；
本机装 v1.0.0 跑 `--update-now` → 日志「[自更新] 下载进度 100%」→ 安装目录 version.json = 1.1.0 →
发布版启动自检 plugins=7、token-usage 正常（真实 GitHub 链路实测通过，详见 docs/design/11）。
（历史：当时也准备了 winget 清单，后来决定不做 winget 分发，清单与脚本已删除。）



### 实现进度（2026-11-28：v1.3.0 —— 光标图像越界根治 + 副屏自由布局 + 设置窗口重构）

方案与根因分析见 **docs/design/13-cursor-boundary-and-layout.md**。

| 能力 | 位置 | 说明 |
|---|---|---|
| 光标边界内缩 | `Core/Takeover/CursorConfinement.cs`、`Core/Display/MonitorBounds.cs` | 裁剪矩形在「与其它显示器相邻的边」上按光标位图尺寸内缩；相邻判定用几何（溢出矩形求交） |
| 光标度量 | `App/Interop/Win32CursorMetrics.cs` | `GetCursorInfo` + `GetIconInfo` 读位图尺寸与热点，按 96 DPI 归一化并取历史最大值 |
| 显示器 DPI | `App/Interop/Win32DisplayTopology.cs` | `GetDpiForMonitor`（主屏再与 `GetDpiForSystem` 取大值）；`DisplayInfo` 增加 `Dpi` |
| 硬约束复用 | `Core/Takeover/CompatDisplayEngine.cs` | 裁剪与位置拉回都改用「可活动矩形」；裁剪恢复区分良性（Windows 重置为更大范围）与真篡改 |
| 自由布局模型 | `Core/Settings/LayoutItem.cs`、`LayoutModes.cs` | 位置尺寸存比例（0..1）；`AppSettings.LayoutMode` + `Layout` |
| 布局数据通路 | `App/Hosting/DashboardHost.cs`（`WriteLayout`）、`web-data/layout.json` | 页面 fetch 布局；宿主拖拽保存后重写 |
| 页面拖拽/缩放 | `src/frontend/js/dashboard.js`、`css/dashboard.css`、`index.html` | 编辑模式下卡片**与壁纸层**可拖动、右下角手柄缩放，底部「保存/取消/重置」工具条 |
| 编辑模式 | `Core/Takeover/TakeoverController.cs`（`SetLayoutEditMode`）、托盘「编辑副屏布局…」 | 编辑期间挂起光标裁剪；与「过界手势解锁」是两条独立轴；页面未就绪时在 `DashboardReady` 补发状态 |
| 设置窗口重构 | `App/SettingsWindow.xaml(.cs)`、`App/Settings/*Page.xaml(.cs)` | 左侧菜单 + 右侧内容；每个插件一个独立设置页（图标/名称/id/版本/说明区分） |
| 插件可区分 | `Plugins/PluginManifest.cs`（`icon`/`description`）、`plugins/*/manifest.json` | manifest 新增两个可选字段，缺省照常加载 |
| 调试开关 | `--edit-layout` | 启动即进布局编辑模式（配合 `--dev-sim` 可无外接屏验证布局链路） |

实测（本机：主屏 2880×1800@200%，副屏在右 2560×1080@100%）：

1. **光标越界根治**：接管后 `GetClipCursor` = `0,0–2816,1800`（物理像素；右边正好内缩一个光标宽度 64px@200%），
   左/上/下三边不内缩；光标位图不再可能画到副屏；
2. **布局闭环**：进编辑模式 → 页面 7 张卡片全部可编辑 + 工具条出现（自检 `mode=grid free, editable=7, bar=true`）；
   拖动卡片 → 「保存布局」→ `layout.json` 与 `settings.json` 落盘 → 编辑模式退出、光标裁回；
   重启后按比例还原（自检卡片位置与保存前一致）；
3. **壁纸也参与布局**：编辑模式把壁纸缩到半屏 → 保存 → 重启后仍是半屏（layout.json 含 `wallpaper` 条目）；
4. **设置窗口**：16 个菜单项（8 个分类 + 7 个插件子项）逐个选中，无未处理异常；
5. 单测 211 项全过（新增 `CursorConfinementTests` 10 项 + 过界手势恢复不误报 1 项）。

**v1.3.0 已公开发布**（2026-11-28）：Release `v1.3.0` 四件套已上传
（Setup.exe / full.nupkg / delta.nupkg / releases.win-x64.json，安装包 SHA256 `f9a66f9f…f8803`）；
本机用已安装的 v1.2.0 跑 `--update-now` → 日志「[自更新] 下载进度 100%」→ 装到 1.3.0 → 实测接管/裁剪/布局全部正常。
**winget 分发已放弃**（2026-11-28 用户决定）：新包入库需 winget-pkgs 维护者人工 approve，
节奏不可控 → 两个 PR（#491687 / #491790）已关闭，清单与提交脚本已从仓库删除。
分发只保留 GitHub Releases 安装包 + 应用内检查更新（Velopack 差分包）。

---

## 实现进度（2026-11-29，M16：App 层纯逻辑下沉 + 单测补齐）

### 背景

对抗式审查（design/15 §4）留下的一条债：**App 层零测试**。
测试项目只引用 Core / Content / Plugins，写在 WPF 页面里的逻辑等于没有回归网——
v1.2.0 的「设置保存崩溃」就是这么漏出去的。
本轮先立规矩，再按规矩搬：AGENTS.md 新增约束「App 层（WPF）不写可测逻辑」。

### 本轮下沉（页面只留胶水与展示文案）

| 原位置 | 下沉到 | 单测 |
|---|---|---|
| `PluginPage.ReadBusinessError`（厂商业务错误码解析：MiniMax `base_resp.status_code` / MiMo `error.message`） | `Core/Secrets/SecretProbe.cs` | `SecretProbeTests`（13 项） |
| `PluginPage` 的 HTTP 结论翻译（401/403/404/其它） | `Core/Secrets/SecretProbe.Describe` | 同上 |
| `PluginPage.ToJson`（控件值 → JSON，按字段类型分派） | `Plugins/PluginSettingValue.cs` | `PluginSettingValueTests`（12 项） |
| `PluginPage.BuildField` 的默认值回填（数字「0.##」等） | `Plugins/PluginSettingValue.ToDisplayText` | 同上 |
| `ScenesPage` 的场景名校验（空名 / 重名，忽略大小写） | `Core/Settings/Scene.ValidateName` | `SceneNameValidationTests`（7 项） |
| `SchedulePage` 的时间解析（24 小时制、拒绝越界） | `Core/Settings/SceneSchedule.TryParseTime` | `SceneScheduleTimeTests`（9 项） |

### 顺带修掉的一个「两份实现」问题

`WallpaperPage.UpdateWallpaperHint` 自己枚举文件扩展名来统计素材，与
`Content/WallpaperCatalog.Classify` **是两份实现**，已经开始不一致
（UI 漏了 `.gif/.tif/.tiff`；多个网页 URL 时 UI 只算 1 个，实际是 N 个）。

处置：素材判定只留 `WallpaperCatalog` 一份，新增 `WallpaperCatalog.Summary()`
（纯派生自 `Items`，可单测），设置页改用它渲染提示文案。→ `WallpaperCatalogTests` +3 项。

### 结果

- 单测：**269 → 319 项全过**（新增 50 项）；
- 构建：Debug / Release 均 0 警告 0 错误；
- 行为变化：**无**（文案与判定逻辑等价，壁纸提示反而与真实轮播内容一致了）。

### 后续可继续下沉（不急）

`SecondaryPage`（托管窗口区域选择）、`App.xaml.cs` 剩余组合根逻辑、
`SettingsWindow` 的页面路由。当前它们要么依赖 WPF 控件，要么已有 Core 层的等价物。
