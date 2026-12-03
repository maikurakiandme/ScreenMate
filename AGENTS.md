# ScreenMate — 项目规范

> 本文件是本项目的约束文档，所有改动前先读本文件。调整规范时：先改本文档、再改实践。

## 项目是什么

Windows 常驻托盘小工具。外接屏幕时进入「接管模式」：

1. **单屏假象**：让系统和其他软件都认为只有主屏一个屏幕——鼠标不会滑出主屏，窗口不会跑到副屏；
2. **副屏专用**：副屏不黑屏，只显示本软件提供或指定的内容（插件、图片、动态壁纸、指定应用窗口）；
3. **托盘快捷操作**：左键单击切换「接管模式 ⇄ 正常模式」，右键打开设置与其他功能；
4. **插件机制**：支持灵活添加小插件。

## 当前状态

- 阶段:**v1 已完成**(M1-M14 已完成并实测通过:接管闭环、过界手势/插件管理/壁纸层/开机自启、开发模拟模式/视频壁纸、插件导入/排序/卸载、插件生态、副屏场景、网页壁纸、场景定时切换、产品化收尾、多副屏选择器 + 宿主应用窗口搬运、真机回归 + 接管健壮性、副屏交互去误触、**发布收尾(两态图标/使用说明/打包自检)**;进度明细见 docs/design/01「实现进度」);**M15 Token 用量插件已完成并发布 v1.1.0(2026-11-28,见 docs/design/12)**;**v1.2.0 已发布**(2026-11-28:设置保存崩溃 + 光标越界漏进副屏 + 任务栏空白窗口;Release `v1.2.0` 已上传,本机已通过更新器升级实测);**v1.3.0 已发布**(2026-11-28:光标图像越界的根因修复 + 副屏自由布局(拖拽/缩放)+ 设置窗口重构,方案见 docs/design/13-cursor-boundary-and-layout.md);**v1.3.1 已发布**(2026-11-28:光标边界二选一(精确/保守)+ 布局编辑器拖拽重做 + 版本号规则,方案见 docs/design/14-cursor-boundary-and-layout-fix.md;Release `v1.3.1` 已上传,本机已通过更新器升级实测);**v1.3.2 已发布**(2026-11-28:修「点击图标无反应」--`--update-now` 残留进程占着单实例互斥体;复盘与新约束见 docs/design/11「进程生命周期约定」;Release `v1.3.2` 已上传,本机已装 1.3.2 并实测「已是最新版本 + 命令行模式自动退出」);**2026-11-28 对抗式代码审查已完成一轮加固**:SSRF 拦截重定向/DNS 解析、密钥请求前缀白名单 + 限流、插件目录缓存、诊断开关、设置写入串行化、`App.xaml.cs` 瘦身、CI 与规范文件--方案与落地记录见 docs/design/15;**v1.3.3 已发布**(2026-11-29:本轮加固 + 修「换副屏后不重新接管」;Release `v1.3.3` 已上传,本机已通过**更新器增量升级实测**(delta 268KB));**v1.4.0 已发布**(2026-11-29:插件供给侧闭环--示例插件随包一键安装 + `tools/package-plugin.ps1` 打包工具 + 插件目录文档,方案见 docs/design/16;Release `v1.4.0` 已上传,本机已通过**更新器增量升级实测**(1.3.3 → 1.4.0,delta 200KB,`Successfully applied 1 delta patches`）)；**v1.5.0 已发布**（2026-11-29：托盘用量提示——正常模式悬停托盘图标在模式行下方显示 Token 用量与重置时间（条形 + 百分比 + 绝对重置时间 + ⚠），宿主侧取数（孪生解析）+ 插件设置开关 `showInTray`，方案见 docs/design/12「托盘用量提示」；Release `v1.5.0` 已上传，本机已通过**更新器增量升级实测**（1.4.0 → 1.5.0，delta 300KB，`Successfully applied 1 delta patches`））；**v1.5.1 开发中**（2026-11-29：接缝裁剪光标——副屏光标碎片的结构性解法（把系统光标位图在接缝侧裁透明 + 位置不变式）+ 保守模式三处实锤 bug 修复（含端点换算/形状度量陈旧/缩放取整）+ 旧自绘/隐藏/透明替换实现退役，方案见 docs/design/21；构建 ✅ 435 项单测全过；**真机验证通过**（2026-11-29 两轮：碎片消除/边缘可达/角落可达/快速滑动，见 docs/design/21 §七/§十）；**v1.5.1 已发布**（2026-11-29：接缝裁剪光标——副屏光标碎片的结构性解法 + 保守模式三处实锤 bug + 角落可达（裁剪矩形分段）+ `CopyCursor` 无导出的隐性失败清除 + 「自动」接入智能（MPO 开→智能），方案见 docs/design/21；Release `v1.5.1` 已上传，本机已通过**更新器增量升级实测**（1.5.0 → 1.5.1，delta 应用 + `--veloapp-updated` 重启钩子）））；**v1.6.0 开发中**（2026-11-29：拓扑变化统一处理——①插拔外接屏自动启停接管（记忆态 + 可选强制开关）；②拔屏残留仪表盘修复（副屏消失 = 无条件清理）；③主屏切换无缝迁移；④拼接方向/位置矩阵补强 + dev-sim 摆位；方案与落地记录见 docs/design/22；构建 ✅ 477 项单测全过；**真机验证通过**（2026-11-29：拔屏无残留、自动接管记忆态/强制/启动语义、主屏切换无缝迁移、6 摆位矩阵 + 热插拔链路全部通过，见 docs/research/05 §5））；**v1.6.0 已发布**（2026-11-29：拓扑变化统一处理——插拔自动接管（记忆态+强制开关）+ 拔屏残留修复（副屏消失=无条件清理）+ 主屏切换无缝迁移 + 拼接方向矩阵，方案见 docs/design/22；Release `v1.6.0` 已上传，本机已通过**更新器增量升级实测**（1.5.1 → 1.6.0，delta 0.3MB，`Successfully applied 1 delta patches` + `--veloapp-updated` 重启钩子））；**v1.7.0 已发布**（2026-11-29：布局编辑器——网格底纹（比例网格三档）+ 四类吸附（网格线/卡片边缘中心/屏幕/等距）+ 智能参考线 + 多选/对齐/等宽/等距分布 + 撤销重做 + 方向键微调与数值面板，方案与实施记录见 docs/design/23；构建 ✅ 487 项单测 + 前端 38 项单测全过（CI 已接前端单测）；**真机验证全部通过**（2026-11-29，含两轮修复：修饰键点击跟手、重进编辑模式后卡片粘鼠标））；**v1.7.1 已发布**（2026-12-01：托盘用量浮窗——系统 tooltip 是 shell 画的比例字体纯文本 → 条形/百分比/厂商名三类信息永远对不齐；改成宿主自绘的 WPF 浮窗——五列 Grid 像素级对齐 + 连续渐变细条 + 低额度整行淡红底（不再加 ⚠）+ 跟随系统浅色/深色主题 + 水平居中于托盘图标；方案见 docs/design/24；构建 ✅ 473 项单测 + 38 项前端单测全过；**真机验证通过**：悬停托盘图标（图标在溢出区）→ 浮窗出现在图标正上方、真实数据、列严格对齐；移开即收起；浅深两套配色、插件开关 `showInTray` 均实测；Release `v1.7.1` 已上传 GitHub（Setup 82.9MB / full 75.7MB / delta 0.3MB），本机已通过**更新器增量升级实测**（1.7.0 → 1.7.1，`Successfully applied 1 delta patches`））；**v1.8.0 开发中**（2026-12-02：托盘信息区——托盘从「用量插件的私有 UI」升格为**宿主的信息区**（插件只提供结构化内容，双通道：宿主代取 + 插件推送 `tray.publish`/权限 `tray`）；视觉对齐系统托盘气泡（系统级 Acrylic backdrop + DWM 圆角 + 88% 遮罩 + 底边贴「容器顶边 - 4 DIP」）；品牌色单一来源 = manifest `theme`（修「副屏 MiMo 纯色 / 托盘渐变」不一致）；修「右键菜单被浮窗遮挡」；悬停延迟 500ms 同系统；方案见 docs/design/25；构建 ✅ 502 项单测 + 38 项前端单测全过；**真机验证通过**（2026-12-02：底边与系统气泡对齐——系统 1322 / 我们 1320，差 1 物理 px；Acrylic + DWM 圆角 + 阴影到位；品牌色 MiniMax 渐变 / MiMo 纯色与副屏同源；右键菜单不再被遮挡；悬停 500ms 延迟同系统；通道 B 用 `tray-demo` 示例插件实测通过）；**v1.8.0 已发布**（2026-12-02：Release `v1.8.0` 已上传 GitHub（Setup 82.9MB / full 75.7MB / delta 0.3MB），本机已通过**更新器增量升级实测**（1.7.1 → 1.8.0，`Successfully applied 1 delta patches`），升级后已安装版托盘浮窗实测正常）；**v1.8.1 已发布**（2026-12-02：修「一直弹出现未知错误」——WPF 渲染目标死掉后每条窗口消息都抛 OutOfMemoryException（不是缺内存），异常提醒连环轰炸 + 死掉的窗口不自愈；改成同一错误 10 分钟只提醒一次（重复计数汇总）+ 渲染目标死掉自动换新窗口（容器重建、托盘信息区丢弃重建）+ 旧 WebView2 在途桥消息静默丢弃，方案见 docs/design/26；构建 ✅ 517 项单测 + 38 项前端单测全过；恢复链路实测通过；Release `v1.8.1` 已上传 GitHub（Setup 82.9MB / full 75.7MB / delta 0.3MB），本机已通过**更新器增量升级实测**（1.8.0 → 1.8.1，`Successfully applied 1 delta patches`），升级后接管与仪表盘实测正常）；**v1.8.2 已发布**（2026-12-02：修「鼠标移到托盘图标上 → 浮窗不出现 → 系统卡顿 → 崩溃退出」——根因一：托盘图标定位在 UI 线程上遍历**全桌面 UIA 子树**（本机实测某第三方窗口一棵子树 9.2 秒）→ UI 线程被卡死 9~20 秒、浮窗永远弹不出来、系统被判「未响应」；根因二：WinForms 的异常默认走「弹自己的 ThreadExceptionDialog」，而该对话框构造函数取系统图标时抛 ArgumentException → 二次异常逃出 WndProc → 0xc000041d 直接崩进程；修法：UIA 只查托盘窗口 + 放后台线程 + 悬停判定下沉 Core 可单测 + WinForms 改 CatchException 并自己兜所有托盘回调；方案见 docs/design/27；构建 ✅ 525 项单测 + 38 项前端单测全过；**真机验证通过**：悬停溢出区第一排图标 → 浮窗 0.8 秒内出现、CPU 增量 0.03s/秒（修复前是 9~20 秒卡死）、canary 实测「WinForms 回调里抛异常 → 记日志且进程存活」）；**Release `v1.8.2` 已上传 GitHub**（Setup 82.9MB / full 75.7MB / delta 0.3MB），本机已通过**更新器增量升级实测**（1.8.1 → 1.8.2，`Update.exe apply` + `--veloapp-updated` 重启钩子），升级后已安装版托盘悬停实测通过：浮窗出现、CPU 增量 0.03s/秒）
- **v1.8.3 已发布**（2026-12-02：修「托盘图标右键 → 菜单弹不出来 → 悬浮信息区变白板 → 程序崩溃」——根因不是托盘逻辑，是 **GDI 句柄泄漏**：`GetIconInfo` 每次调用都新建 hbmMask/hbmColor 两张位图、MSDN 要求调用方 `DeleteObject`，我们从没删过 → 光标度量 200ms 采样一次 → 约 10 个 GDI 对象/秒 → **17 分钟打满 10000 个** → 所有依赖 GDI 的绘制全崩（ToolStrip 菜单画不出来 / WPF 渲染目标 GetDC 失败变白板 / 进程崩）；修法 = 读完立刻 `DeleteObject` + 加 GDI 对象数看门狗（≥1000 警告、≥5000 托盘提示）+ 新增 `--gdi-probe` 诊断工具 + 两个回归脚本（`tray-context-menu-check.ps1` / `gdi-usage-watch.ps1`）；方案与证据见 docs/design/28；构建 ✅ 531 项单测 + 38 项前端单测全过；**真机验证通过**（接管模式连跑 22 分钟 GDI 恒定 73、右键菜单回归通过、悬停回归通过）；**Release `v1.8.3` 已上传 GitHub**（Setup 82.9MB / full 75.7MB / delta 0.2MB），本机已通过**更新器增量升级实测**（1.8.2 → 1.8.3，`Successfully applied 1 delta patches in 5.03s` + `--veloapp-updated` 重启钩子），升级后托盘右键菜单与悬停面板实测正常）
- **v1.9.0 已发布**（2026-12-03：托盘信息区**回退到系统 tooltip**——自绘浮窗要自己管位置/材质/圆角/阴影/主题/DPI/命中测试/资源释放，v1.7.1→v1.8.3 连续出的事故（菜单被遮、渲染目标白板、UIA 定位卡死 9~20 秒、GDI 泄漏打满 10000）**全都不是排版问题**；系统 tooltip 这些全是 shell 管的，零成本。**内容层与插件通道一行不改**（`TrayInfoService` / `TrayInfoParser` / `tray.publish` / `tray.clear` / 权限 `tray` / 宿主代取通道全保留）；删掉自绘整套（`TrayInfoWindow` / `SystemTheme` / `TrayIconLocator` / `TrayHoverDetector`）→ 顺带干掉 v1.8.2 那条 UIA 卡死风险链。排版下沉 Core `Tray/TrayTooltipText`（纯逻辑，21 项单测）：条形用 `█`+`▒`（GDI 实测四种候选字体**全部等宽**；不能用 `■`+`□` 差 24px/8格，也不能用 `█`+`░` 在 Segoe UI Variable 下差 8px）+ 百分比右对齐 3 字符 + 标题放条形之后；硬约束 `NotifyIcon.Text` ≤127 字符、单行 ≤47 半角（shell 按词折行）；**真机验证通过**（用户实机截图：溢出区里悬停 → 系统 tooltip 正常弹出，4 行内容全对，103/127 字符）；方案与**测量方法教训**（hover 行为不能用合成鼠标测 / Win11 托盘提示由 XAML 渲染不产生 tooltips_class32 / 可靠判据是读 UIA accessible Name）见 docs/design/29；构建 ✅ 546 项单测 + 38 项前端单测全过；**Release `v1.9.0` 已上传 GitHub**（Setup 82.9MB / full 75.7MB / delta 0.3MB），本机已通过**更新器增量升级实测**（1.8.3 → 1.9.0，`Found 1 delta release(s) between 1.8.3 and 1.9.0` + `Applying 1 patches to ScreenMate-1.8.3-win-x64-full.nupkg` → 基包对上了、没退回全量包），升级后已安装版托盘提示实测正常（4 行、117/127 字符））
- **v1.9.1 已发布**（2026-12-03：修 v1.9.0 的两个真机验出的小问题——①**省略号语义误导**：省略号挂在最后一行行尾会显示成「现在 12:11:19…」，看着像时间被截断、实际是「后面还有行被丢掉」→ 改成**单独占一行**；②**回归脚本长度误报**：它量的是 UIA accessible Name，而 shell 会在前面加应用名（实测 `ScreenMate `）→ 把前缀算进长度 → 误报「136 > 127 超限」（实际写入 126/127）→ 改成先剥掉前缀再量。顺带修回归脚本另一处缺陷：溢出区弹层是 **XAML island，只认真实指针输入** → **合成点击打不开**（与悬停同一个坑）→ 改成提示用户手动开弹层而不是给假 FAIL。**插件通道真机验通**（装 tray-demo：提示里出现「本机时间: 现在 17:32:46」，日志 `[tray.publish] 插件 tray-demo 发布了 1 个分区` 每 5s 一次）+ **127 满载行为正确**（插件第 2 个条目被挤掉 → 丢尾部行 + 省略号独立成行）；构建 ✅ 546 项单测全过；**Release `v1.9.1` 已上传 GitHub**（Setup 82.9MB / full 75.7MB / delta 0.2MB），本机已通过**更新器增量升级实测**（1.9.0 → 1.9.1，日志 `applying zsdiff patch` → `Successfully applied 1 delta patches in 6.2s` → 组装出完整包），升级后已安装版托盘提示实测正常）（2026-12-02：修「托盘图标右键 → 菜单弹不出来 → 悬浮信息区变白板 → 程序崩溃」——根因不是托盘逻辑，是 **GDI 句柄泄漏**：`GetIconInfo` 每次调用都新建 hbmMask/hbmColor 两张位图、MSDN 要求调用方 `DeleteObject`，我们从没删过 → 光标度量 200ms 采样一次 → 约 10 个 GDI 对象/秒 → **17 分钟打满 10000 个** → 所有依赖 GDI 的绘制全崩（ToolStrip 菜单画不出来 / WPF 渲染目标 GetDC 失败变白板 / 进程崩）；修法 = 读完立刻 `DeleteObject` + 加 GDI 对象数看门狗（≥1000 警告、≥5000 托盘提示）+ 新增 `--gdi-probe` 诊断工具；方案与证据见 docs/design/28）
- 已确认决策：①**v1 只做兼容模式**（光标裁剪 + 窗口守卫 + 置顶容器）；原计划的 v2 专业模式（Specialized Display + 自定义合成器）**随「只支持一块外屏」决策整体作废**，不再作为路线备选；②副屏内容：纯展示为主 + 过界手势（长按 Alt 解锁、松开裁回）；③技术栈 **.NET 10 + WPF + WebView2**（net10.0-windows；原定 .NET 8 已于 2026-11-10 EOL，经用户确认升级）；④插件 = Web 模块、本地即信任无沙箱；⑤宿主应用窗口保留在 v1；⑥**视频壁纸 = 仪表盘页内 `<video>` 背景层**（系统硬解，实测见 docs/research/04-video-decode-pipeline.md），独立解码进程降为备选；⑦**只支持一块外屏**（2026-11-18 用户确认：产品形态就是「主屏 + 一块副屏」，**多副屏同时接管不做**）
- 下一步：**不再做 winget 分发**（2026-11-28 用户决定）：新包入库要 winget-pkgs 维护者人工 approve，
  我们控制不了节奏，维护成本不划算 → 已关掉两个 PR（#491687 / #491790），清单与提交脚本已删除。
  分发只留两条路：**GitHub Releases 安装包** + **应用内检查更新**（Velopack 差分包）
  - **已接受的边界（非待办）**：插件共享页面导致 `pluginId` 可伪造 → 第三方插件能读到用量数据（读不到密钥）。
    密钥侧已收紧到位（宿主代持 + DPAPI + URL 前缀白名单 + 频率上限），剩余泄露面是「插件能冒用别人的 id 读设置/用权限」。
    方案与现状见 docs/research/00 的 **R8 插件隔离与凭据边界**；
    **只要不开放第三方插件市场就无需处理**——真要开放时，先做「每插件独立 WebView2」或「iframe + 宿主按消息来源反推真实 id」
  - 已完成：接管健壮性强化 + 真机回归（混合 DPI）+ 副屏交互去误触 + 发布收尾（图标/说明/打包自检）、**自动更新链路（Velopack + GitHub Releases，M1–M8 全部完成，真实 GitHub 链路实测通过）**、**v1.0.0 已公开发布**（https://github.com/maikurakiandme/ScreenMate ）
  - **不做**：多副屏同时接管（产品边界：只做一块外屏）
- **发布边界**：已授权发布 v1.0.0 / v1.1.0 / v1.2.0 / v1.3.0 / v1.3.1 / v1.3.2 / v1.3.3 / v1.4.0（公开仓库 + GitHub Release）；**后续版本发版前仍需先问用户**
  - **版本号规则（2026-11-28 用户确认）**：修 bug 这一类**只加第三位**（补丁号，如 1.3.0 → 1.3.1），
    **不加第二位**（次版本号），避免版本号膨胀；只有明确的大功能才动第二位，且要用户点头。
  - 发版流程已工具化：`tools/pack.ps1` 打包 → `tools/publish_github_release.py` 走 GitHub API 建 release + 传附件（凭据取自 git credential manager，不落盘）
  - **不要用已发布过的版本号重跑 `tools/pack.ps1`**：重打会覆盖 `dist\vp` 里该版本的历史 nupkg，
    后续 delta 的**基包**就与用户机器上装的那份对不上 → 用户升级时 Velopack 放弃增量包、
    退回下载 75MB 全量包（真机踩过：2026-11-29）。
    `pack.ps1` 现在会用 `dist\vp\published-hashes.json`（版本 → full nupkg 哈希）比对并直接报错；
    **验证打包链路请用新版本号，或 `-SkipSmoke`**。
- 新增依赖须先问（已授权清单见 docs/design/01「计划依赖」）
- 关键实现约束（详见 docs/design/01「实现约束」）：
  - **进程必须 Per-Monitor V2 DPI 感知**（`src/ScreenMate.App/app.manifest`），屏幕坐标一律用物理像素
  - **WebView2 的 CoreWebView2 只能在 UI 线程使用**，后台线程推事件必须切回 UI 线程
  - **插件脚本必须 IIFE 包裹**（顶层 `let/const` 重名会让后加载的插件静默失败）
  - **插件密钥一律由宿主代持**：Key 不进插件 JS、不进 `plugin-settings`（明文 JSON）、不进日志；
    插件通过 `net.fetchSecret` 让宿主带密钥发请求（仅内置插件 + manifest 域名白名单 + 必须 https）；
    落盘用 DPAPI(CurrentUser)（`Core/Secrets/SecretProtector.cs`，P/Invoke crypt32.dll）。
    **内置插件 id 是保留 id**：用户插件不得同名覆盖（否则能顶掉内置插件的密钥声明）
  - **插件身份不可信**（2026-11-28 对抗式审查结论）：所有插件跑在同一个 WebView2 文档里，
    `pluginId` 由插件自报 → 插件能伪造别人的 id。
    后果：能冒用别人的权限（读系统信息、走网络代理）与**用**别人的密钥发请求（读不到明文）。
    现行边界：**密钥请求必须命中 manifest 的 `urlPrefixes`（URL 前缀级白名单）+ 频率上限
    （30 次 / 10 分钟）**；`net.fetch` 必须走 `NetProxy`（禁内网、重定向逐跳校验）。
    **开放第三方插件市场前必须先做隔离**（每插件 iframe 或独立 WebView2，宿主用消息来源反推真实 pluginId），
    方案与代价见 docs/research/00「R8 插件隔离与凭据边界」
  - **`net.fetch` 的网络边界由宿主强制**（`Core/Net/NetProxy.cs`）：
    仅 http/https、禁内网地址（**含 DNS 解析后的 IP**）、禁自动重定向（宿主手动跟随，≤3 跳，每跳重新校验）、
    超时 ≤30s、响应 ≤2MB
  - **诊断能力不进用户默认路径**：页面自检、数据桥自检、视频帧率探测、DevTools
    只在 `--diagnostics`（或环境变量 `SCREENMATE_DIAGNOSTICS=1`）下开启。
    **因此：打包自检与真机回归脚本启动应用时必须带 `--diagnostics`**（它们的断言依赖自检输出）
  - **WPF 对象只能在 UI 线程访问**：启动类 / 后台类任务一律走 `App.RunInBackground`
    （内部是 `Dispatcher.InvokeAsync`，**不能用 `Task.Run`**）；
    跨线程异常会直接变成「某个功能默默不生效」（真机事故：2026-11-29 冒烟）
  - **设置/密钥写入要串行化**：`SettingsStore` / `SecretStore` 内部加锁
    （UI 线程保存与后台定时器落盘可能同时写同一个 .tmp）
  - **布局编辑器的吸附/对齐/撤销算法在前端纯函数模块**（`src/frontend/js/layout-engine.js`，有 `node --test` 单测），
    `dashboard.js` 只做 DOM 胶水——算法改动必须带单测，胶水改动跑 `--dev-sim --edit-layout` 冒烟（docs/design/23）。
    注意两条语义：**网格线吸附跟随网格显隐**（网格隐藏 = 不吸网格线）；**等距吸附的判定标准是修正量 ≤ 阈值**
    （= 离吸附目标的距离，与线吸附同一标准），不是「两段间距差 ≤ 阈值」。
  - **App 层（WPF）不写可测逻辑**：设置页与 App 里的**纯逻辑必须下沉到 `ScreenMate.Core` / `ScreenMate.Plugins`**，
    页面只留「读控件 → 调纯逻辑 → 回填控件」的胶水与展示文案。
    理由：App 层没有任何自动化测试（测试项目只引用 Core/Content/Plugins），
    写在 `UserControl` 里的逻辑等于没有回归网——v1.2.0 的「设置保存崩溃」就是这么漏出去的。
    规矩：**新增/修改一段 UI 逻辑时，同步把纯逻辑搬进 Core/Plugins 并补单测**；
    已经搬走的见 `Core/Secrets/SecretProbe.cs`、`Plugins/PluginSettingValue.cs`、
    `Core/Settings/Scene.TryValidateName`、`Core/Settings/SceneSchedule.TryParseTime`。
    需要留 WPF 依赖的（控件树、文件对话框、Process.Start）才允许留在 App 层
  - **后台任务必须兜异常**：未观察的 Task 异常会被静默吞掉 → 统一走 `App.RunInBackground`（记日志）
  - **未处理异常不连环弹；WPF 渲染目标死掉要换窗口自愈**（docs/design/26）：
    渲染目标死掉后**该窗口的每条窗口消息**都会抛 `OutOfMemoryException`（`HwndTarget.UpdateWindowSettings`，
    **不是缺内存**）→ 异常提醒一律走 `Core/Diagnostics/ErrorAlertThrottle`（同错误 10 分钟一次，重复计数汇总）；
    判定走 `Core/Diagnostics/RenderFailureClassifier`；恢复 = **换掉窗口**（新 HwndTarget = 新渲染目标，
    容器整体重建），重建后旧 WebView2 的在途桥消息回复必须静默丢弃（`DashboardHost.TryUseCore`），
    否则 `respond` 抛错会被当成桥调用失败再回一次错（连环报两串）
  - **宿主窗口的 topmost 层必须还原**：托管窗口被提到 topmost 后，退出接管要连 z 序一起还原（`GetWindowPlacement` + `HWND_NOTOPMOST`）
  - **跨 DPI 搬运窗口分两种**：只要挪位置（窗口守卫）→ `SWP_NOSIZE` 单次移动，尺寸原样保留；要落到指定区域（托管窗口）→ 先只移动、再设尺寸（docs/design/10-takeover-robustness.md）。一次调用同时改位置+尺寸时，尺寸会按调用方 DPI 上下文换算而失真
  - **看门狗间隔 250ms**：光标能越过边界的最坏时间 ≈ 看门狗间隔（1s 间隔 = 近 1s 暴露窗口）
  - **光标约束是四层，不是单靠裁剪**（详见 docs/design/10-takeover-robustness.md §2.1 与 docs/design/13-cursor-boundary-and-layout.md）：
    ① Windows **切换前台窗口时会清掉裁剪矩形**（不是被第三方程序改坏的，旧日志的告警是误判）；
    ② 焦点变化钩子（`ForegroundWatcher`，WinEvent）→ ~2ms 补回裁剪；
    ③ **16ms 光标硬约束循环** → 裁剪不对就补、光标越界就 `SetCursorPos` 拉回主屏边界（“精准只在主屏内”的硬保证）；
    ④ 良性清空（被重置为整个虚拟桌面）不记日志、不弹托盘，否则每次切窗口都刷屏；
    ⑤ **光标图像边界**（`CursorBoundary` + `SeamClipPlanner` + 设置「光标在主屏边缘的行为」）：前三层都只管**位置**，
       而 `ClipCursor` 也只管位置 —— 光标贴边时整张位图会画到隔壁屏上（用户看到的「副屏左边缘一块光标碎片」）。
       **这一层有三个模式（v1.5.1 起重构为「接缝裁剪光标」，docs/design/21-seam-clipped-cursor.md）**：
       - 「保守」（默认）：裁剪矩形在**与其它显示器相邻的边**上按**光标墨迹范围**内缩
         （含端点换算 + 1px 安全余量；200% 缩放下约 26 物理像素），图像绝不越界，
         代价是那一条边差一点够不到。**这是唯一 100% 可靠的物理解法**——
         硬件光标画在 GPU 独立叠加平面上，应用层无法控制它的绘制范围。
       - 「精确」：裁剪矩形 = 主屏完整矩形 → 热点能到屏幕最边缘（与单屏一致），
         代价是光标图像会有一小截画到副屏左缘（异缩放下还是**放大一倍**的）；
       - 「智能」（接缝裁剪光标，实验性）：把**系统光标槽位的位图**在接缝侧裁透明
         （`CursorSlotSwapper`）→ 硬件平面无内容可画，碎片**物理上不存在**；
         裁剪深度随距离收缩到 0，热点可达最后一列（差 2~3 物理像素），观感与单屏一致。
         **不变式**（`SeamClipPlanner`）：任何一帧画出的墨迹 ≤ 热点距接缝距离 − 1；
         位图替换未确认生效期间按「可能还在画的旧图」内缩 → 替换永远不生效时自动等价于保守，不裸奔。
       **接缝裁剪的硬约束（都是真机/沙箱踩出来的）**：
       - **`CopyCursor` 在 user32.dll 里没有导出**（调用抛 `EntryPointNotFoundException`）——
         只能用 `CopyIcon`。历史实验的透明替换全被这个坑静默吞掉、一次都没生效过；
       - `SetSystemCursor` 会**销毁传入句柄** → 快照原始光标必须先 `CopyIcon`；
         每次 `CopyIcon`/`CreateIconIndirect` 都是新句柄 → 不释放会泄漏 → 反复进出后崩溃；
       - 替换**可能不生效** → 每次替换后必须**读回校验**（重读槽位位图核对墨迹深度），
         校验不过 → 退回保守模式，绝不出错或露出碎片；
       - 读不到系统光标位图 / 看门狗拉不起来 → 一律**退回保守模式**；
       - 全局光标资源被换掉后进程崩了 = 用户光标永久残缺 → **第一次替换前必须拉起看门狗子进程**
         （`ScreenMate.App.exe --cursor-guard <pid>`，死后 `SPI_SETCURSORS` 一键重置全部系统光标）；
       - 墨迹范围是**含端点**的（`InkRight = maxX - hotX`）→ 换算必须按像素块
         （`ScaleInkExtent`：ceil((n+1)×to/from)−1 + 1px 余量）；按比例长度算会丢端点那一列
         → 2× 缩放下 1~2px 碎片常驻副屏（用户看到的「一小条放大的鼠标」）；
       - 光标形状度量必须**句柄一变就重采样**（`Win32CursorMetrics`），
         200ms 间隔会在换形状瞬间（窗口边框的 ⇔ 墨迹翻倍）露出碎片；
       - 进出接管带留 **64px 迟滞**（16px 会来回闪）；接管带宽度 = 墨迹延伸 + 6px 提前量；
       - **分段处理**：只有「墨迹真能碰到副屏」的横向带内才内缩（带按横向墨迹外扩）；
         没有相邻屏的角落段（如副屏竖直居中时主屏右缘的上下两段）放开到屏幕边缘；
         横向提前量 = 速度 × 20ms（封顶 240px），盖住矩形切换的 16ms 时延。
  - **光标碎片的真根因是 MPO（多平面叠加），不是「Windows 不裁剪光标」**（docs/research/06）：
    开着 MPO 时，光标画在 GPU 的**硬件叠加平面**上 → 跨输出时两个输出各画一部分、不按边界裁剪
    → 主屏右缘的光标图像会「流」到副屏左缘；异缩放（主屏 200% / 副屏 100%）时那段还是按主屏
    栅格化的 → 在副屏上就是一只**放大一倍**的箭头；混合显卡（两块屏分属不同 GPU）时是跨 GPU 交接，更容易错乱。
    **硬件平面在鼠标移动时即时更新**，「隐藏系统光标」「透明替换」都会被底下窗口的 `SetCursor`
    （响应 `WM_SETCURSOR`）改回去 → 跟它抢时序必输（docs/design/20 的 8 连败）。
    现行解法是**不抢时序**：把位图在接缝侧裁透明（见上 ⑤），「画什么」由我们说了算。
    **根治**（可选；**改系统注册表要先问用户**）：关 MPO（`HKLM\SOFTWARE\Microsoft\Windows\Dwm` →
    DWORD `OverlayTestMode=5` + 重启，NVIDIA/微软官方方案）→ 光标由 DWM 合成、Windows 自己按输出裁剪。
    → 设置项「自动（推荐）」按 MPO 状态选策略（MPO 关→精确；MPO 开→智能=接缝裁剪位图）；
    探测见 `MultiPlaneOverlayProbe`，状态与修复指引直接显示在设置页里。
  - **Win32 结构体布局必须与文档一致（v1.5.1 修掉三个隐形 bug）**：
    - `ICONINFO` = `{hbmMask, hbmColor, xHotspot, yHotspot}`（24 字节）。
      写成 Win3.1 老布局（`fIcon` 在前）会让读回来的值整体错位 → **光标墨迹从来没读到过**；
    - `CURSORINFO` = `{cbSize, flags, hCursor, ptScreenPos}`（24 字节）。漏 `flags` → `GetCursorInfo` 静默失败；
    - 光标的**掩码位图是「上 AND、下 XOR」双倍高** → 光标高度 = 掩码高度 / 2；行宽用 `GetObject` 的 `bmWidthBytes`；
    - **野句柄不能交给 GDI**：`catch (Exception)` **接不住** `AccessViolationException`（默认策略下进程直接消失）→ 
      尺寸/句柄要先校验，位图结构尾部要垫字节防越界写。
  - **凡 Win32 「新建了对象交给调用方」的 API，读完必须销毁**（v1.8.3 修 GDI 句柄泄漏，docs/design/28）：
    - `GetIconInfo` **每次调用都新建 hbmMask / hbmColor 两张位图**，MSDN 明写「the calling application
      must manage these bitmaps and delete them with DeleteObject」→ 不删 = **每次漏 2 个 GDI 对象**；
    - 本项目里 `GetIconInfo` 在**光标度量的热路径**上（200ms 一次）→ 约 10 个/秒 → **17 分钟打满 10000**
      → 所有依赖 GDI 的绘制全崩：托盘右键菜单画不出来（ToolStrip.OnPaint 抛 ExternalException）、
      托盘信息区变白板（WPF 渲染目标 GetDC 失败）、进程崩。症状与「托盘逻辑写错了」极像，极难定位；
    - **GDI / USER 对象有每进程上限（默认各 10000）**：泄漏不会立刻报错，而是十几分钟后以
      「界面画不出来」的形式炸给你看 → **「界面突然画不出来 / 变白板 / 崩溃」先查资源计数**
      （`GetGuiResources`），别先怀疑 UI 逻辑；
    - **新增 Win32 互操作路径后必须跑 `ScreenMate.App.exe --gdi-probe`**（诊断工具，
      在单实例互斥体之前分流）→ 任何热路径的 GDI 对象增量都必须是 **0**；
    - 应用内已有 GDI 对象数看门狗（`Diagnostics/GdiUsageWatcher`，30 秒一次）：
      ≥1000 记警告、≥5000 记警告 + 托盘提示 → 泄漏不会等到崩溃才被发现。
  - **副屏布局是自由拖拽的**（docs/design/13-cursor-boundary-and-layout.md）：
    - 布局存**比例**（0..1，`settings.json` 的 `LayoutMode` + `Layout`），换分辨率不跑偏；
    - 页面从 `web-data/layout.json` 读布局，宿主拖拽保存后重写该文件；
    - 编辑模式 = 托盘「编辑副屏布局…」→ **挂起光标裁剪**（不然够不到副屏），
      页面显示拖拽把手 + 底部工具条；编辑模式与「过界手势解锁」是两条独立的轴，谁生效谁解锁；
    - 页面加载完成前就要开编辑模式 → 宿主在 `DashboardReady` 时补发一次状态，页面也要能接住
    - **拖拽必须用「拖拽遮罩 + 指针捕获」**（v1.3.1 修复，docs/design/14）：
      卡片里可能有 iframe / 视频等独立文档，指针移进去事件就归了那个文档 → 拖拽会“卡住”；
      所以 pointerdown 时在 body 上盖一层全屏 `.sm-drag-overlay` 接管后续 pointermove/up，
      并对它 `setPointerCapture`。缩放手柄 28px，缩放时显示尺寸数字。
  - **非模态窗口不能赋 `DialogResult`**：WPF 只允许给 `ShowDialog` 打开的窗口赋 `DialogResult`，
    否则抛 `InvalidOperationException` → 未处理异常**直接带崩整个进程**（真机事故：点「保存」→ 界面卡住 → 进程消失）
  - **设置窗口是左侧菜单 + 右侧内容**（docs/design/13-cursor-boundary-and-layout.md）：
    每个插件一个独立设置页（图标/名称/id/版本/说明区分）；页面自己 `Load`/`Capture`，
    窗口只管导航与保存；设置窗口是**非模态**的 → **不能赋 `DialogResult`**
  - **插件 manifest 可选字段**：`icon`（emoji/图标文字）与 `description`（一句话说明），
    用来在设置菜单里区分插件；缺省也能正常加载（插件 API 版本不变）
  - **托盘应用不能在任务栏留空白窗口条目**：后台用的 `HwndSource`（热键接收窗口等）默认是普通顶层窗口，
    即使摆在 (-32000,-32000) 也会占一个任务栏位置 → 必须加 `WS_EX_TOOLWINDOW`（工具窗口不进任务栏/Alt+Tab）。
    真窗口（设置/欢迎引导/容器）该出现就出现
  - **托盘信息区是宿主的能力，插件只提供内容**（docs/design/25 + **29**，v1.8.0 → v1.9.0 回退）：
    - **宿主拥有**：排版、预算、内容分组顺序；
      **插件只提供结构化分区**（标题/品牌色/条目），不碰像素；
    - **两条通道汇入同一个模型**（`Core/Tray/TrayInfoService`）：
      ①**宿主代取**（内置插件 token-usage，正常模式没仪表盘也能显示）；
      ②**插件推送**（桥方法 `tray.publish` / `tray.clear`，权限 `tray`，第三方插件用，
      需要仪表盘在跑）；
    - **一次发布 = 该来源的全量分区**（宿主整体替换）→ 密钥删了/数据没了不会留残影；
    - **来源 id 由宿主按桥调用身份确定**，payload 不能指定别人的来源；
    - 宿主硬校验（`Core/Tray/TrayInfoParser`）：分区 ≤8、每分区条目 ≤20、文本 ≤64 字、
      颜色必须 `#RRGGBB`、百分比钳到 0..100；
    - **品牌色只有一份来源 = manifest 的 `theme.providers`**（副屏 JS 与宿主 C# 都读它）：
      v1.7.1 的托盘色是手写的第二份定义，结果 MiMo 在副屏是纯色、在托盘成了渐变；
      ⚠️ 系统 tooltip 是纯文本 → **品牌色与 emoji 图标画不出来**（渲染层忽略，
      但 `theme` 仍对副屏卡片有效）；
  - **托盘信息区 = 系统托盘 tooltip（纯文本），不再自绘浮窗**（docs/design/29，v1.9.0）：
    - **为什么回退**：自绘浮窗要自己管位置/材质/圆角/阴影/主题/DPI/命中测试/资源释放，
      v1.7.1→v1.8.3 连续出的事故（菜单被遮、渲染目标白板、UIA 定位卡死 9~20 秒、
      GDI 句柄泄漏打满 10000）**全都不是排版问题**；系统 tooltip 这些全是 shell 管的，零成本；
    - **排版规则全在 Core 的 `Core/Tray/TrayTooltipText.cs`**（纯逻辑，有单测）；
      App 层只负责「内容变了 → 重排 → 写 `NotifyIcon.Text`」；
    - **条形必须用等宽字形**：用 `█`(U+2588) + `▒`(U+2592)——
      实测（GDI `GetTextExtentPoint32`，9pt，Segoe UI / Segoe UI Variable Text /
      MS Shell Dlg 2 / Tahoma）这一对**四种字体全部等宽**；
      **不能用 `■`+`□`**（Segoe UI 下差 3.09px/字形 → 8 格差 24px，这正是 v1.5.0
      「三类信息都对不齐」的元凶），**也不能用 `█`+`░`**（Segoe UI Variable 下差 1px/字形）；
    - **百分比右对齐到 3 字符**（`100%` / ` 43%`）→ 数字列严格对齐；
      紧跟的 `%` 比数字宽（9.82 vs 6.47px）→ `%` 号有 ≤2.4px 残差（比例字体的天花板）；
      **保留 `%`**（裸数字容易被误读）；
    - **标题必须放在条形之后**（放前面会把条形列顶歪），且**只挂在该分区第一行**（省字符）；
    - **厂商名/标题列放弃对齐**（字母宽度不等 M 10.78 / i 2.91 → 空格补不齐）→ 自然流；
    - **两条硬约束**（实测）：`NotifyIcon.Text` 总长 **≤127 字符**（.NET 6+ 超长抛异常）；
      单行 **≤47 半角字符**（shell 按词折行，红线约 50）→ 超宽行会被拦腰折断、条形被甩到下一行；
    - **装不下时丢尾部行 + 标 `…`**（模式行永远保留）；
    - **多行靠 `\n`**（系统托盘自带按钮的 szTip 就是多行，v1.5.0 真机确认）；
    - **低额度用行尾 `⚠`**（系统 tooltip 没颜色，只能用符号；⚠ 渲染成彩色 emoji，不影响列对齐）；
    - **溢出区照样显示（2026-12-03 真机确认）**：图标折叠进「^」时，系统 tooltip **照常弹出**
      （docs/design/29 实测 + 用户截图）；docs/design/24 当年的「不出现」结论是错的 →
      **hover 触发的行为不能用合成鼠标测**（Win11 弹层是 XAML island，只认真实指针移动）；
      可靠的校验手段 = **读 UIA 可访问名**（legacy 图标的 accessible Name 就是 `NotifyIcon.Text` 全文）；
    - **WinForms 的异常绝不能让它弹自己的错误对话框**（docs/design/27）：
      WinForms 在消息回调里抛异常时的默认动作是弹 `ThreadExceptionDialog`，
      而这个对话框的构造函数要取系统图标（`SystemIcons.GetStockIcon`），
      本机它抛过 `ArgumentException` → 二次异常逃出 WndProc → **进程直接死**（0xc000041d，2026-12-02 真机事故）。
      → `App.Main` 里 `SetUnhandledExceptionMode(CatchException)` + 自己接 `Application.ThreadException`（只记日志）；
        **所有托盘回调（菜单项 Click / 菜单 Opening / 托盘图标 MouseClick）自己 try/catch**
        （`TrayIconController.Guard`）；`Notify()`（托盘气泡）也要兜异常
        （WinForms 的 `ShowBalloonTip` 在提示文字为空时直接抛 ArgumentException）；
  - **z 序守护在定时器线程跑就别碰 WPF 属性**：只读缓存的 HWND 与矩形，否则 `调用线程无法访问此对象`
  - **鼠标按住时不裁回光标**：否则副屏上的点击会落到主屏窗口上（`InputModeWatcher` 推迟锁定）
  - **拓扑变化统一走「拓扑对账」**（docs/design/22）：插拔副屏、换主屏、改分辨率、电源恢复、启动对账
    都经 `TakeoverController.ReconcileTopologyAsync`（决策在 Core `TopologyChangePlanner`，纯逻辑可单测）；
    App 只接线（快照 + 400ms 去抖 + 托盘提示）；**丢失事件不进去抖**（残留要抢在 Windows 搬窗之前）
  - **副屏消失 = 无条件清理**：撤容器 / 解锁光标 / 还原托管窗口 / 停守卫**不依赖状态机事件成功**
    （残留事故 2026-11-29：旧代码事件被状态机拒绝就什么都不清，拔屏后仪表盘被 Windows 搬到主屏残留）
  - **自动接管 = 记忆态 + 可选强制**：`LastTakeoverIntent`（持久化；进接管记 true、手动退出/紧急恢复记 false、
    被动拔屏保持）+ `AutoTakeoverOnConnect`（强制开关，默认关）；语义矩阵见 docs/design/22
  - **`TakeoverController.ToggleAsync` 按状态机路由、`EnterAsync` 只从 Normal 进入**：
    降级态 `IsActive=false` 会误走 EnterAsync 把状态机打乱（Active 时重复进入同理），2026-11-29 修
  - **接管迁移（换主屏 / 改分辨率）走 `IDisplayEngine.ReconfigureAsync`，不重置接缝光标快照**：
    迁移时系统光标槽位里可能正画着裁剪变体，重拍快照会把变体当原始图存下来；`Prepare` 幂等（快照只拍一次）
  - **Velopack 启动钩子必须在启动第一行**：`App.xaml.cs` 里自写 `Main`（csproj 用 `<StartupObject>` 指定，`App.xaml` 降级为 `Page`），`VelopackApp.Build().Run()` 必须在任何其它启动逻辑之前——Velopack 靠它接管安装/更新/卸载钩子
  - **命令行模式（`--update-now`）跑完必须退出进程**：这个模式不建托盘图标，进程活着就一直占着单实例互斥体
    `Local\ScreenMate.SingleInstance` → 之后点图标启动的新实例直接退出 → 表现为「点击后无反应」（2026-11-28 真机事故）
  - **单实例判定用「带超时的 WaitOne」，不用「构造时是不是第一个」**：已有实例正在退出时新实例要能接管；
    真的有实例在跑时发命名事件 `Local\ScreenMate.ShowRequest` 通知它弹托盘提示，**绝不静默退出**
  - **更新走「本地目录 / GitHub Releases」两套源**：客户端源码里的更新源地址是占位值，发布前必须确认（见 docs/design/11-auto-update.md）
- **无外接屏时用内置「开发模拟模式」**（`--dev-sim` / `--dev-preview` / 托盘「开发：模拟副屏」），方案见 docs/research/03-headless-debugging.md
  - **`--edit-layout`**：启动后直接进入「编辑副屏布局」模式（调试 / 自动化验证布局链路用）
- **有外接屏时用真机回归脚本**：`tools/regression/real-screen-regression.ps1 -Phase basic|hosted|zorder|interact`（可加 `-Exe dist\ScreenMate\ScreenMate.App.exe` 验发布版），清单与结果见 docs/research/05-real-screen-regression.md
- **自动更新**：`tools/pack.ps1 -Version x.y.z` 产出安装包 + 更新包 + 版本索引（需全局工具 `vpk`，版本与 Velopack 包一致）；不依赖 GitHub 的闭环验证用 `--update-now --update-source <目录>`，详见 docs/design/11-auto-update.md
- **发版流程**（打包 → 推 tag → 建 Release → 本机增量升级实测）：完整步骤、**必踩的六个坑**（tag 推晚了会变成 untagged → 客户端 404；重打包毁 delta 基包；正式实例占互斥体导致自检失败；WebView2 残留锁目录；GitHub 网络不稳要重试；别删远端 tag）与检查清单：**docs/design/30-release-process.md**
- 后续调研任务见 `docs/research/00-research-backlog.md`

## 目录结构约定（什么放哪）

```
ScreenMate/
├── AGENTS.md                  # 本规范（唯一，规范问题只看这里）
├── README.md                  # 产品定义与使用说明（面向人）
├── ScreenMate.slnx            # 解决方案（.NET 10 新格式）
├── docs/
│   ├── research/              # 调研笔记，命名 NN-主题.md（英文文件名）
│   └── design/                # 架构/设计文档，命名 NN-主题.md（英文文件名）
├── src/
│   ├── ScreenMate.App/        # WPF 主程序：托盘、容器窗口、设置窗口、组合根
│   │   ├── Hosting/           # 仪表盘宿主、数据桥、热键、容器表面
│   │   ├── Interop/           # Win32 封装（显示器拓扑、光标裁剪、窗口枚举/搬运/托管）
│   │   ├── Tray/              # 托盘图标
│   │   └── Windows/           # 副屏容器窗口（WebView2）
│   ├── ScreenMate.Core/       # 状态机、显示器引擎边界、设置存储（无 UI 依赖，可单测）
│   ├── ScreenMate.Content/    # 壁纸内容引擎、宿主窗口管理（Content/Hosting）
│   ├── ScreenMate.Plugins/    # 插件宿主、manifest 解析、安装器（导入/卸载/排序）、JS 桥
│   └── frontend/              # 仪表盘前端（HTML/JS/CSS + 插件 SDK）
├── plugins/                   # 内置插件（clock、sysmon、calendar、countdown、todo、weather、token-usage）；用户插件在 %APPDATA%\ScreenMate\user-plugins\
├── examples/                 # 示例插件（focus-timer、quick-note、daily-quote），随包输出到程序目录 examples\plugins\，设置页可一键安装
├── templates/                 # 插件模板（plugin-template），随包输出到程序目录 templates\
├── tests/                     # 单元测试（项目名 ScreenMate.Core.Tests 是历史遗留；实际覆盖 Core / Content / Plugins 三层）
├── assets/                    # 托盘图标等静态资源（用到时再建）
└── tools/                     # spike 脚本等，不随包分发（用到时再建）
```

命名与语言：

- 文档正文用中文；代码、命令、变量名、文档文件名用英文
- 文档文件名：英文小写-短横线（kebab-case）+ 两位序号前缀，如 `01-display-api-notes.md`
- 文档一律「结论先行」：先写结论/待决策，再写论据

## 何时清理

- 临时调研草稿的结论并入正式文档后，删除草稿
- 生成的图片/视频等产物放 `.pi/generated-*`，不进 git，定期清理
- **不留空占位文件、不建空目录**：今天用不到的东西今天不建

## 验证

- 构建：`dotnet build ScreenMate.slnx`
- 测试：`dotnet test`（2026-11-29：487 项全过）+ 前端单测 `node --test "tests/frontend/*.test.mjs"`（布局引擎 38 项；注意用 glob，`--test` 接目录会报 MODULE_NOT_FOUND）
- **CI**：`.github/workflows/ci.yml`（push / PR 自动在 windows-latest 上 build + test + 前端单测；打包与真机回归不入 CI）
- 运行自测：`ScreenMate.App.exe --takeover`（启动即接管）、`--settings`（启动即开设置窗口）
- 打包：`powershell -NoProfile -ExecutionPolicy Bypass -File tools\pack.ps1 -Version x.y.z` → `dist\ScreenMate\`（发布目录）+ `dist\vp\`（Setup.exe / nupkg / releases.win-x64.json）；需全局工具 `vpk`（`dotnet tool install -g vpk --version 1.2.161`，版本须与 Velopack 包一致）
- 验证自动更新（不碰 GitHub）：装 `dist\vp\ScreenMate-<版本>-win-x64-Setup.exe`（静默参数是 `--silent`，**`/quiet` 无效** —— 会弹 GUI 向导并卡住），再对本地目录跑 `ScreenMate.App.exe --update-now --update-source <dist\vp 绝对路径>`，看日志里的「[自更新]」与 `%LOCALAPPDATA%\ScreenMate\current\version.json`；方案见 docs/design/11-auto-update.md
- **打包插件**（给插件作者）：`powershell -NoProfile -ExecutionPolicy Bypass -File tools\package-plugin.ps1 -Path <插件目录>` → `dist\plugins\<id>-<version>.zip`（manifest.json 在包根）；现成插件清单见 `docs/plugin-catalog.md`
- 无外接屏时调试：`--dev-sim [n]`（模拟 n 块副屏，默认 1；容器切窗口化预览）、`--dev-sim-side <摆位>`（模拟副屏摆位：right / left / top / bottom / topright / topleft / bottomright / bottomleft，验证任意拼接方向的接缝几何）、`--dev-preview`（只显示仪表盘预览窗口，不接管）；托盘右键「开发：模拟副屏」可随时开关。方案与验证清单见 docs/research/03-headless-debugging.md
- **调试开关**：`--diagnostics`（或环境变量 `SCREENMATE_DIAGNOSTICS=1`）打开页面自检 / 帧率探测 / DevTools；默认不开（省启动时间、少刷日志）
- **托盘提示预览**：`--tray-preview`（旧名 `--usage-preview` 仍可用）把最终托盘提示文字**打到日志**
  （逐行带宽度估算，排版目检用；docs/design/29）
- **有外接屏时跑真机回归**：`powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/real-screen-regression.ps1 -Phase basic|hosted|zorder|hotplug-watch`（会接管光标，会临时改写 settings.json 并自动还原）
- **托盘悬停回归**：`powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/tray-hover-check.ps1`（找托盘图标 → 读它的 **UIA 可访问名**（= NotifyIcon.Text 全文）→ 断言内容可读且长度 ≤127；**图标在溢出区时需要人工点开「^」弹层** —— Win11 的 XAML 弹层只认真实指针输入，合成点击打不开，脚本会明确提示；docs/design/29 + 30）
- **GDI 句柄泄漏自检**：`ScreenMate.App.exe --gdi-probe`（在单实例互斥体之前分流，不影响正在跑的实例）→ 逐段跑热路径并打印 GDI 对象增量，**任何一段的增量都必须是 0**；改了 Win32 互操作路径必跑（docs/design/28）
- **托盘右键菜单回归**：`powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/tray-context-menu-check.ps1`（右键托盘图标 → 断言 ToolStrip 下拉窗口真的出现 + 新日志里没有绘制类异常；docs/design/28）
- **GDI 对象数观察**：`powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/gdi-usage-watch.ps1 -Minutes 20`（接管模式下连看 20 分钟，GDI 对象数必须**不涨**；旧实现 17 分钟就打满 10000）
- 发版前手动冒烟清单：见 `docs/design/01-v1-architecture.md`「验证计划」与两处「实现进度 → 实测通过」
- **收冒烟进程只按精确 PID 杀自己启动的那个，禁止 `taskkill //IM` 按镜像名**：
  镜像名会把用户正在跑的正式实例一并杀掉（真机事故 2026-11-29：dev 冒烟收尾误杀接管中的正式实例）。
  另注意**单实例互斥体**：正式实例在跑时 dev 构建启动即退（不报错），冒烟结果为空 → 冒烟前先确认无实例在跑，
  跑完再把正式实例拉回来（`%LOCALAPPDATA%\ScreenMate\current\ScreenMate.App.exe`）
- 每次改完必须跑构建 + 测试；涉及接管/宿主/UI 的改动补跑对应冒烟项

## 开发纪律

- **调研先行**：选型产出 = 结论 + 理由 + 备选方案对比，写入 `docs/research/`，用户确认后再动手写代码
- 大改动（架构、技术栈、目录结构调整）先出方案，用户确认后动手
- 以下操作必须先问用户：引入新依赖、改系统配置、加开机自启/注册表项、安装驱动、发布
- 密钥、token、密码不进代码、不进 commit、不进日志
- 不为了让代码跑起来注释掉报错或加绕过标记，找根本原因
