# 10 规模化到 100 张插件卡片（架构评估与改造方案）

> 状态：**现行**（2026-12-13 评估 + 用户拍板；**P0 / P1 已落地**，P2 真机 4K 验收待做）。
> 2026-12-16 注：插件运行时已由「Shadow DOM + blob 脚本」改为**每插件独立源 iframe（R8 隔离）**，
> 见 [docs/archive/11-plugin-market.md](../archive/11-plugin-market.md) §6.2；本文里关于 Shadow DOM / blob / 合成卡片的描述是当时的实现记录，
> 规模化约束的现行表述以 AGENTS.md 为准。
> 结论先行：现有技术栈（.NET 10 + WPF + 单 WebView2）成立，**渲染管线与插件运行时需要一次改造**，
> 才能支撑「100 张精美卡片 + 全局光效 + 4K@60 稳态 + 低内存」。

## 结论

- **能装下 100 张卡**：单 WebView2 单文档里 100 张卡 ≈ 2000 个 DOM 节点，节点数和 JS 堆都不是瓶颈；
  真正先撞墙的是**合成成本**（每卡一次 `backdrop-filter`）与**运行时**（无调度、无隔离、桥在 UI 线程、整页重载）。
- **技术栈不改**：不做每插件独立 WebView2（100 套进程组内存会涨到 10GB 级），
  不做整个卡片层 Canvas/WebGL 重写（会让插件作者失去 HTML/CSS 这套最高效的界面工具）。
- **用户拍板的四个决策（2026-12-13）**：
  1. 性能基线：**4K@60 稳态**（静态画面 60fps，交互/光效变化不掉到 30fps 以下；2K 向下兼容）。
  2. 光效精度：**氛围光近似**（共享全屏光场 + 每卡 CSS 变量承接；不做逐像素遮挡/折射）。
  3. API 演进：**只维护一套 API**（当前无第三方插件；内置 6 个插件一起迁移，不留 v1 兼容包袱，
     为将来开放插件市场打干净地基）。API 主版本仍为 `apiVersion: 1`（契约语义不变，能力为增量扩展）。
  4. 动画策略：**自动预算 + 性能档位**（宿主限制同时运行的动画卡片数；设置里提供 性能 / 平衡 / 省电 三档）。

## 现状瓶颈（改前，2026-12-13）

| # | 位置 | 问题 | 影响 |
|---|---|---|---|
| 1 | `frontend/css/dashboard.css` `.plugin` | 每张卡各自 `backdrop-filter: blur()` + `saturate()` | N 张卡 = N 个模糊表面；壁纸轮播改 `background-image` 会让全部失效重算；4K + 核显先打满 GPU |
| 2 | 前端 DOM 模型 | 卡片各自 `overflow:hidden`，无共享舞台像素层 | 跨卡片光效（台灯照亮邻居）无法表达 |
| 3 | `frontend/js/screenmate.js` | 每次 `call()` 都 `addEventListener('message')`、每个监听器各自 `JSON.parse` | 在途请求多时 O(n²) 解析与监听器抖动 |
| 4 | `DashboardHost.OnWebMessageReceived` | 桥消息在 UI 线程处理；`settings.get` 同步读文件 | 100 个插件启动 = UI 线程 100 次同步文件读 |
| 5 | `dashboard.js` 插件加载 | `<link>` 进 `document.head`（全局 CSS）、`<script>` 进全局作用域 | 100 个插件类名/全局变量冲突是必然事件（仅靠 IIFE 约定） |
| 6 | 生命周期 | 插件增减 / 设置保存走 `Reload()` / `Navigate()` | 100 张卡全销毁重建，联网插件全部重拉 |
| 7 | 调度 | 每插件自持 `setInterval`，宿主无统一节拍 / 帧预算 | 定时器零散触发、无法统一暂停；性能档位无处生效 |
| 8 | 度量 | 无帧时间 / 长任务 / 内存探针，无 100 卡压测 | 「100 卡」目标无法验证 |

## 目标架构（改后）

```
┌─ 壁纸层（不变）
├─ 光效层（新增：全屏低分辨率 canvas，只画光，pointer-events:none）
├─ 卡片层（DOM，每卡 Shadow DOM 隔离 + 容器查询自适应）
├─ 卡片玻璃质感（预模糊壁纸纹理：background-attachment:fixed 采样；不再每卡 backdrop-filter）
└─ 宿主运行时（SDK v2：单监听 + 批量桥 + 托管定时器 + 动画预算 + 增量 mount/unmount）
```

### 1. 单次模糊取代每卡模糊（P0）

- 壁纸变化时在页面里**离线烤一张模糊图**（canvas：1/4 分辨率 + `blur(Npx) saturate(s)` → blob URL），
  写入 `--card-backdrop`；卡片用
  `background-image: linear-gradient(var(--glass-fill), var(--glass-fill)), var(--card-backdrop)` +
  `background-attachment: fixed; background-size: cover` 采样同一张图（视口对齐）。
- 结果：模糊只算一次（换壁纸时），100 张卡每帧只是同一张 GPU 纹理的裁切绘制。
- 关闭模糊 / 系统「减少透明度」/ 高对比度：`--card-backdrop: none`，退化为半透明纯色（与旧行为一致）。
- 生成失败（跨域污染等）：同样退化纯色，不阻塞加载。

### 2. 插件隔离与加载（P0）

- **样式**：每张卡 `plugin-body` 挂 Shadow DOM；插件 `style.css` 通过 `fetch` 文本 → `CSSStyleSheet` →
  `adoptedStyleSheets` 注入自己的 shadow root。设计 token 用 CSS 自定义属性继承穿透 shadow 边界。
- **脚本**：宿主 `fetch` 插件源码 → 包一层 `(function(ScreenMate){…})(facade)` → blob URL `<script>` 执行
  （CSP `script-src` 放行 `blob:`，不用 `unsafe-eval`）；顶层声明与注册都被隔离，`document.currentScript` 依赖消失。
- **卸载/更新**：`PluginHost.mount / unmount / update / sync`；宿主推 `pluginsChanged` 事件替代整页 Reload。
- **尺寸自适应**：`.sm-scope` 设 `container-type: size`（插件可用 `@container`）；`ResizeObserver` 推
  `ctx.size` 与 `onSizeChanged({w,h})`。

### 3. 运行时 v2（P0）

- SDK：单 `message` 监听 + `Map<id, resolver>`；同一微任务内的 `call()` 合并成 `bridge.batch` 一条消息；
  超时保护；宿主 `BridgeDispatcher` 支持批次（同一批内相同方法的结果去重复用）。
- `ctx.setInterval(fn, ms)`：宿主管控的定时器（单调度器 + 暂停/恢复），替代插件裸 `setInterval`。
- 设置读取走内存缓存（`PluginSettingsStore` 缓存 + Save/Delete 同步更新），UI 线程不再同步读盘。
- 列数 / 插件清单变更由事件下发，不再 `Navigate()` 整页重载。

### 4. 光效层（P1）

- API：`ctx.light.set({ color, intensity, radius, falloff })` / `ctx.light.clear()`，位置取卡片中心；
  宿主限制同时活跃光源数（上限 4）。
- 渲染：`#effects-layer` 全屏低分辨率 canvas 画径向渐变（`lighter` 合成）；每张受影响卡片写 CSS 变量
  （`--sm-light-color / --sm-light-x / --sm-light-y / --sm-light-strength`），卡片 `::after` 径向渐变承接。
- 预算：静止光源 0 开销；变化时 ≤30fps；半径外卡片不更新；省电档关闭光效。
- 明确不做：逐像素遮挡 / 阴影 / 折射（需要整个舞台进 WebGL 合成）。

### 5. 动画预算 + 性能档位（P1）

- 设置项 `PerformanceTier`：`performance`（性能优先）/ `balanced`（默认）/ `saver`（省电）。
- 页面按档位限制**同时运行的动画卡片数**（性能 16 / 平衡 6 / 省电 0）：
  周期性扫描 `card.getAnimations({subtree:true})`，超出预算的暂停（`pause()`），预算恢复后恢复。
- 省电档同时关闭光效层与背景模糊（`--card-backdrop: none`）。

### 6. 验证工具（P1）

- 页面参数 `?stress=N`（生成 N 张合成卡片，测量帧时间 / 长任务 / JS 堆，暴露 `window.__smPerf.report()`）。
- `ScreenMate.App.exe --perf-probe [n]`：单独跑一个窗口加载 `stress=N`，等待后读报告并打日志。

## 分阶段与验收

| 阶段 | 内容 | 验收 |
|---|---|---|
| P0 | 单次模糊 / Shadow DOM + 脚本包装 / SDK v2 批量桥 / 托管定时器 / 设置缓存 / 增量挂载 / 尺寸观测 | `check.ps1` 全绿；6 个内置插件在 `--dev-sim` 与设置页冒烟通过；`--stress=100` 页面无报错 |
| P1 | 光效层 + 光效 API / 性能档位 + 动画预算 / `--perf-probe` / `--plugins-probe` | `--perf-probe 100` 报告帧时间 p95 ≤ 33ms（1080p 基线），无长任务异常；设置页三档可切 |
| P2 | 4K 真机 100 卡压测、按结果调预算 / 档位阈值 | 真机验收记录归档到 `docs/research/regression-reports/` |

## 落地记录（2026-12-13）

- **P0/P1 已实现**：
  - 单次模糊：`frontend/js/backdrop.js` 换壁纸时烘焙模糊纹理 → `--card-backdrop`；
    `dashboard.css` 卡片改用 `background-attachment: fixed` 采样，删掉每卡 `backdrop-filter`。
  - 隔离：`frontend/js/plugin-host.js`（Shadow DOM + `adoptedStyleSheets` + blob 脚本 + facade）；
    CSP `script-src` 加 `blob:`、`connect-src` 加 `blob:`；用户插件虚拟主机改 Allow CORS（fetch 源码文本）。
  - SDK v2：`frontend/js/screenmate.js` 单监听 + Map + 微任务批量；`BridgeDispatcher` 支持 `bridge.batch`
    与同批去重（权限逐条校验）；`PluginSettingsStore` 缓存 + 文件戳校验。
  - 托管定时器 `ctx.setInterval`；6 个内置插件与模板全部迁移；`ResizeObserver` → `ctx.size` / `onSizeChanged`。
  - 增量生命周期：宿主 `RefreshContent` / `NotifyPluginsChanged` / `SendRuntimeConfig` + 页面
    `pluginsChanged` / `layoutChanged` / `runtimeConfig` 事件；设置保存不再 Navigate/Reload。
  - 光效：`frontend/js/effects.js` + `#effects-layer` canvas + `--sm-light-*`；`ctx.light.set/clear`。
  - 性能档位：`PerformanceTier`（设置 → 外观 → 性能档位）；动画预算每 1.5s 扫描一次（16 / 6 / 0 张）。
  - 探针：`--perf-probe [n] [--size WxH]`（`--size` 是**目标物理像素**，按系统 DPI 换算窗口 DIP；
    带 CDP `Performance.getMetrics` 指标）、`--plugins-probe`、`?stress=N&perf=1`；
    批量对比脚本 `tools/perf-probe.ps1`（默认跑 1080p / 1440p / 4K / 4540×2160 等效 4K 面积四档）。
  - 自适应降级看门狗：`frontend/js/watchdog-logic.js`（纯逻辑 + node 单测）+ `effects.js` 执行；
    每 2s 一个窗口，p95 超 `max(22ms, 名义×1.75)` 连续 2 窗降级，连续 8 窗好帧回升；
    降级等级 0→3：动画预算减半 → 全部暂停动画 → 关光效；写 `data-perf-degrade` 并记插件日志。
- **实测（2026-12-13，本机 1920×1080 窗口、120Hz 显示器）**：
  - `--perf-probe 100`：100 张合成卡片（含 1 个 light、CSS 动画受预算约束），
    帧时间 p50 8.3ms / p95 8.7ms / 最长 10ms，长任务 0，JS 堆 ~2MB，受影响发光卡片 9 张。
  - `--plugins-probe`：6 个内置插件全部注册并渲染（Shadow DOM / blob 脚本 / 托管定时器链路通过）。
  - 注意：以上是窗口基线，**不是 4K 真机验收**。

## P2 实测：没有 4K 屏时怎么测（2026-12-13 补）

本机是 2880×1800 @200% 的笔记本屏（不是 4K）。用**超大窗口 + 物理像素目标尺寸**测 4K 面积：

- `--size` 是目标**物理像素**；探针按当前 DPI 缩放换算成窗口 DIP（200% 下 3840×2160 → 1920×1080 DIP），
  WebView2 的 backing store 按目标像素面积光栅化 / 合成。
- 报告里的 `viewport.w × dpr` 就是**实际物理视口**；`tools/perf-probe.ps1` 会算 `Vs4K`（相对 3840×2160 的面积比）。
- 有些环境 Windows 会把窗口高度夹到屏幕高度以内（宽度不夹）。真被夹住时用更宽的尺寸补面积即可
  （例如 4540×2160 → 若高度只到 1830，仍 ≈ 100% 4K 面积）；**以报告的实际物理视口为准**。
- CDP `TaskDuration` 是 8s 采样窗口内主线程任务累计秒数（越小越好；主要看有没有长任务 / 重排异常）。

### 2026-12-13 本机实测（100 张合成卡片，平衡档，1 个光源，6 张动画卡预算）

| 目标尺寸 | 实际物理视口 | 4K 面积 | p50 | p95 | 最长帧 | 长任务 | JS 堆 | CDP TaskDuration |
|---|---|---|---|---|---|---|---|---|
| 1920×1080 | 1920×1080 | 25% | 8.3ms | 8.8ms | 9.5ms | 0 | 2MB | 3.84s / 8s |
| 2560×1440 | 2560×1440 | 44% | 8.3ms | 8.7ms | 9.7ms | 0 | 2MB | 3.80s / 8s |
| 3840×2160 | 3840×2160 | 100% | 12.9ms | 13.5ms | 36.4ms | 0 | 2MB | 2.65s / 8s |
| 4540×2160 | 4540×2160 | 118% | 12.6ms | 13.1ms | 53.8ms | 0 | 2MB | 2.78s / 8s |

- **4K 物理像素面积下 p95 ≈ 13.5ms（≈ 74fps），低于 60fps 的 16.7ms 预算**，无长任务；
  200 张卡同面积再测 p95 ≈ 13.2ms（仍有余量）。自动降级未触发（`degradeLevel: 0`）。
  单帧毛刺偶发 36~54ms（系统调度 / 后台任务），p95 不受影响。
- 复查命令：`powershell -NoProfile -ExecutionPolicy Bypass -File tools\perf-probe.ps1`
  （先 `dotnet build ScreenMate.slnx -c Release`；每档约 15s，四档约 1 分钟）。
- 局限：不是物理 4K 输出（DWM 会把超大窗口缩放 / 裁切到本机屏幕），
  **真正的 4K 显示器目检仍留作后续可选**；但栅格化 / 合成面积这个主风险已经量过，
  加上自适应降级看门狗兜底（`watchdog-logic.js`，p95 连续超阈值自动降动画/光效）。

## 二轮落地（2026-12-15）：暂停状态机、自适应、光效示例、内存度量

1. **暂停 / 能耗状态机闭环（宿主真正发事件了）**
   - `Coordinators/SystemStateWatcher`（隐藏 `HwndSource` 收 `WM_POWERBROADCAST` 休眠/恢复、`WM_WTSSESSION_CHANGE`
     锁屏/解锁、`PBT_APMPOWERSTATUSCHANGE` + `GetSystemPowerStatus` 电池状态；不引 `Microsoft.Win32.SystemEvents`）。
   - `Coordinators/RuntimeStateCoordinator`：合并「容器可见性 + 休眠 + 锁屏」→ 发 `visibilityChanged`；
     电池状态 → 发 `powerState { onBattery }`；`DashboardReady` 补发（`Resend`）。容器 `SurfaceVisibilityChanged`
     在显示 / `HideSurface` / `DisposeSurface` 时抛出。
   - 页面：`visibilityChanged` 暂停托管定时器 / 动画预算 / 光效；`powerState` 电池供电时动画预算再减半
     （`ScreenEffects.setBatteryMode`，不落盘、接回电源恢复）。
   - 已知未做：全屏应用盖住副屏的「遮挡」检测（需要窗口枚举 + 判定，容易误报，留作后需）。
2. **自适应布局（尺寸档位）**
   - 网格自动密度：`layout-engine.autoColumns` 上限 6 → 16，评分加入「单元格最小可读尺寸 96×64 + 间隔 / 内边距」，
     100 张卡在 1440×900 逻辑屏 → **11 列 × 10 行**（约 112×71 px/格）；宿主列数钳制同步改 16。
   - 卡片自身 `container-type: inline-size` + 紧凑规则：`@container (max-width: 10em)` 隐藏卡片头
     （自动密度下小卡片把空间留给内容）。
   - manifest 可选 `minSize: { w, h }`（CSS 像素）：自由布局缩放的下限（**声明即为准**，2026-12-17 改：声明了就以声明值为限；不声明才用「内容自然高度」兜底 —— 旧的「与内容自然高度取大」会把自适应内容（天气的降级阶梯）锁死在当前变体，拖不下去）；loader / 页面已接通。
   - 内置插件实际用上自适应：`clock`（`@container` 字号降档）、`weather`（窄卡片收起说明/图标）、
     `sysmon`（`onSizeChanged` 切换紧凑态、收起备注/来源）。
3. **光效示例插件 `lamp`（台灯）**
   - 内置第 7 个插件：设置里开关 / 光色（暖光·中性光·冷光）/ 亮度 / 照射范围；通过 `ctx.light.set/clear` 注册光源，
     实测 `--plugins-probe` 里 `lightSources: 1`、照亮附近 3 张卡片。
   - 图标码位 `E82F`（灯泡）已渲染验证并登记 `tools/design/icon-glyphs.json` + docs/design/40。
4. **内存度量（`tools/perf-probe.ps1`）**
   - 采样探针进程树（App + WebView2 浏览器/渲染/GPU 子进程）：工作集峰值 / 末次、**专用内存峰值**、页面 JS 堆。
   - 实测（100 张合成卡，含动画与光源，200% 缩放）：

     | 目标物理视口 | 4K 面积 | p95 帧 | JS 堆 | 工作集峰值 | 专用峰值 |
     |---|---|---|---|---|---|
     | 1920×1080 | 25% | 8.8ms | 2MB | 623MB | 464MB |
     | 2560×1440 | 44% | 8.7ms | 2MB | 726MB | 578MB |
     | 3840×2160 | 100% | 13.1ms | 2MB | 885MB | 752MB |
     | 4540×2160 | 118% | 13.5ms | 2MB | 933MB | 805MB |

   - 结论：**内存大头是 WebView2 进程组（栅格/GPU 缓冲与 Chromium 自身），不是插件卡片**（JS 堆仅 ~2MB）；
     4K/高密度场景主要涨的是 GPU 侧缓冲。真实 7 个内置插件负载远低于 100 张合成卡；
     追求更省内存的方向是降低 WebView2 采样分辨率/关闭模糊（已有省电档）而非改插件模型。
5. **清理**：删除已无调用方的 `DashboardHost.Reload` / `ScreenContainerWindow.ReloadDashboard`（旧整页重载路径）。
