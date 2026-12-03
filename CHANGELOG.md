# ScreenMate 更新日志

> 本文件记录**已发布版本**的变更。发版流程见 [docs/design/30-release-process.md](docs/design/30-release-process.md)。
> 尚未发布的开发中改动不在这里（以 git 提交为准）。
>
> **版本号规则**（2026-11-28 用户确认）：修 bug 只加第三位（补丁号），不加第二位；
> 只有明确的大功能才动第二位。

## v1.9.1 — 2026-12-03

修 v1.9.0 两个真机验出的小问题。

- **省略号不再挂在行尾**：托盘提示超 127 字符丢内容时，省略号**单独占一行**。
  之前挂在最后一行行尾，看着像「这行的时间被截断」，实际是「后面还有内容被丢掉」。
- **修回归脚本的长度误报**：脚本把系统加在文字前面的应用名也算进了长度 → 误报「超过上限」（实际写入 126/127）。
  改成先剥掉前缀再量。
- 顺带修回归脚本另一处缺陷：溢出区弹层是 XAML island，只认真实指针输入 → 合成点击打不开；
  改成提示用户手动开弹层而不是给假 FAIL。

真机验证：插件通道验通（装 `tray-demo`，提示里出现插件推的内容）+ 127 满载行为正确（丢尾部行 + 省略号独立成行）。

## v1.9.0 — 2026-12-03

**托盘信息区回退到系统 tooltip**（纯文本排版）。

- **为什么回退**：自绘浮窗要自己管位置/材质/圆角/阴影/主题/DPI/命中测试/资源释放，
  v1.7.1→v1.8.3 连续出的事故（菜单被遮、渲染目标白板、UIA 定位卡死 9~20 秒、GDI 泄漏打满 10000）
  **全都不是排版问题**；系统 tooltip 这些全是 shell 管的，零成本。
- **内容层与插件通道一行不改**：`TrayInfoService` / `TrayInfoParser` / `tray.publish` / `tray.clear` /
  权限 `tray` / 宿主代取通道全保留；删掉自绘整套（`TrayInfoWindow` / `SystemTheme` /
  `TrayIconLocator` / `TrayHoverDetector`）→ 顺带干掉 v1.8.2 那条 UIA 卡死风险链。
- **排版下沉 Core** `Tray/TrayTooltipText`（纯逻辑，21 项单测）：条形用 `█`+`▒`
  （GDI 实测四种候选字体**全部等宽**；不能用 `■`+`□` 差 24px/8格，也不能用 `█`+`░` 在 Segoe UI Variable 下差 8px）
  + 百分比右对齐 3 字符 + 标题放条形之后。
- **硬约束**：`NotifyIcon.Text` ≤127 字符、单行 ≤47 半角（shell 按词折行）。
- **测量方法教训**：hover 行为不能用合成鼠标测；Win11 托盘提示由 XAML 渲染，不产生 `tooltips_class32`；
  可靠判据是读 UIA accessible Name。

方案见 [docs/design/29](docs/design/29-tray-tooltip-fallback.md)。

## v1.8.3 — 2026-12-02

修「托盘图标右键 → 菜单弹不出来 → 悬浮信息区变白板 → 程序崩溃」。

- **根因不是托盘逻辑，是 GDI 句柄泄漏**：`GetIconInfo` 每次调用都新建 hbmMask/hbmColor 两张位图、
  MSDN 要求调用方 `DeleteObject`，我们从没删过 → 光标度量 200ms 采样一次 → 约 10 个 GDI 对象/秒 →
  **17 分钟打满 10000 个** → 所有依赖 GDI 的绘制全崩（ToolStrip 菜单画不出来 / WPF 渲染目标 GetDC 失败变白板 / 进程崩）。
- 修法 = 读完立刻 `DeleteObject` + 加 GDI 对象数看门狗（≥1000 警告、≥5000 托盘提示）
  + 新增 `--gdi-probe` 诊断工具 + 两个回归脚本（`tray-context-menu-check.ps1` / `gdi-usage-watch.ps1`）。

真机验证：接管模式连跑 22 分钟 GDI 恒定 73、右键菜单回归通过、悬停回归通过。
方案见 [docs/design/28](docs/design/28-gdi-object-leak.md)。

## v1.8.2 — 2026-12-02

修「鼠标移到托盘图标上 → 浮窗不出现 → 系统卡顿 → 崩溃退出」。

- **根因一**：托盘图标定位在 UI 线程上遍历**全桌面 UIA 子树**（本机实测某第三方窗口一棵子树 9.2 秒）
  → UI 线程被卡死 9~20 秒、浮窗永远弹不出来、系统被判「未响应」。
- **根因二**：WinForms 的异常默认走「弹自己的 ThreadExceptionDialog」，
  而该对话框构造函数取系统图标时抛 ArgumentException → 二次异常逃出 WndProc → `0xc000041d` 直接崩进程。
- 修法：UIA 只查托盘窗口 + 放后台线程 + 悬停判定下沉 Core 可单测
  + WinForms 改 `CatchException` 并自己兜所有托盘回调。

真机验证：悬停溢出区第一排图标 → 浮窗 0.8 秒内出现、CPU 增量 0.03s/秒（修复前是 9~20 秒卡死）。
方案见 [docs/archive/27](docs/archive/27-tray-hover-freeze-and-crash.md)。

## v1.8.1 — 2026-12-02

修「一直弹现未知错误」。

- WPF 渲染目标死掉后，每条窗口消息都抛 `OutOfMemoryException`（**不是缺内存**）→ 异常提醒连环轰炸 + 死掉的窗口不自愈。
- 改成同一错误 10 分钟只提醒一次（重复计数汇总）+ 渲染目标死掉自动换新窗口（容器重建、托盘信息区丢弃重建）
  + 旧 WebView2 在途桥消息静默丢弃。

方案见 [docs/design/26](docs/design/26-render-failure-recovery.md)。

## v1.8.0 — 2026-12-02

**托盘信息区**——托盘从「用量插件的私有 UI」升格为**宿主的信息区**（插件只提供结构化内容）。

- **双通道**：①宿主代取（内置插件 token-usage，正常模式没仪表盘也能显示）；②插件推送
  （桥方法 `tray.publish` / `tray.clear`，权限 `tray`，第三方插件用）。
- **视觉对齐系统托盘气泡**：系统级 Acrylic backdrop + DWM 圆角 + 88% 遮罩 + 底边贴「容器顶边 - 4 DIP」。
- **品牌色单一来源 = manifest `theme`**（修「副屏 MiMo 纯色 / 托盘渐变」不一致）。
- 修「右键菜单被浮窗遮挡」；悬停延迟 500ms 同系统。

> 注：本版的「自绘浮窗」渲染层已在 v1.9.0 回退为系统 tooltip；**内容模型、双通道、插件 API 仍然有效**。
> 方案见 [docs/archive/25](docs/archive/25-tray-info-panel.md)。

## v1.7.1 — 2026-12-01

托盘用量浮窗——系统 tooltip 是 shell 画的比例字体纯文本 → 条形/百分比/厂商名三类信息永远对不齐；
改成宿主自绘的 WPF 浮窗（五列 Grid 像素级对齐 + 连续渐变细条 + 低额度整行淡红底 + 跟随系统主题）。

> 注：本版浮窗已在 v1.9.0 退役（回退系统 tooltip）；**本文的实测数据（列宽/对齐规则）仍是 v1.9.0 排版的依据**。
> 方案见 [docs/archive/24](docs/archive/24-tray-usage-popup.md)。

## v1.7.0 — 2026-11-29

**布局编辑器**——网格底纹（比例网格三档）+ 四类吸附（网格线 / 卡片边缘中心 / 屏幕 / 等距）+ 智能参考线
+ 多选/对齐/等宽/等距分布 + 撤销重做 + 方向键微调与数值面板。

- 吸附/对齐/撤销算法放在前端纯函数模块 `src/frontend/js/layout-engine.js`（`node --test` 单测），CI 已接前端单测。
- 语义：网格线吸附跟随网格显隐；等距吸附的判定标准是修正量 ≤ 阈值。

方案见 [docs/design/23](docs/design/23-layout-editor-grid-snap.md)。

## v1.6.0 — 2026-11-29

**拓扑变化统一处理**——①插拔外接屏自动启停接管（记忆态 + 可选强制开关）；②拔屏残留仪表盘修复
（副屏消失 = 无条件清理）；③主屏切换无缝迁移；④拼接方向/位置矩阵补强 + dev-sim 摆位。

方案见 [docs/design/22](docs/design/22-topology-change-and-auto-takeover.md)。

## v1.5.1 — 2026-11-29

**接缝裁剪光标**——副屏光标碎片的结构性解法（把系统光标位图在接缝侧裁透明 + 位置不变式）
+ 保守模式三处实锤 bug 修复（含端点换算 / 形状度量陈旧 / 缩放取整）+ 角落可达（裁剪矩形分段）
+ `CopyCursor` 无导出的隐性失败清除 + 「自动」接入智能（MPO 开 → 智能）。

真机验证：碎片消除 / 边缘可达 / 角落可达 / 快速滑动。方案见 [docs/design/21](docs/design/21-seam-clipped-cursor.md)。

## v1.5.0 — 2026-11-29

托盘用量提示——正常模式悬停托盘图标在模式行下方显示 Token 用量与重置时间（条形 + 百分比 + 绝对重置时间 + ⚠），
宿主侧取数（孪生解析）+ 插件设置开关 `showInTray`。方案见 [docs/design/12](docs/design/12-token-usage-plugin.md)。

## v1.4.0 — 2026-11-29

插件供给侧闭环——示例插件随包一键安装 + `tools/package-plugin.ps1` 打包工具 + 插件目录文档。

方案见 [docs/design/16](docs/design/16-plugin-supply.md)。

## v1.3.3 — 2026-11-29

安全加固 + 稳定性修复（无新功能）。

- **修掉插件网络代理的 SSRF 漏洞**：请求跳转到内网、域名解析到内网，都会被直接拒绝。
- **带 Key 的请求收紧**：只允许发往插件自己声明的接口路径 + 频率上限（30 次 / 10 分钟）。
- 修「换副屏后不重新接管」；修启动类命令行开关的跨线程异常；修 `--diagnostics` 开关无效。
- 插件权限校验不再每次扫盘；发布版不再每次加载副屏内容都跑自检与帧率探测；
  设置与密钥写入串行化；退出时释放 WebView2；新增 GitHub Actions CI。

方案见 [docs/design/15](docs/design/15-adversarial-review-2026-11.md)。

## v1.3.2 — 2026-11-28

修「点击图标无反应」——`--update-now` 残留进程占着单实例互斥体。复盘与新约束见
[docs/design/11](docs/design/11-auto-update.md)（进程生命周期约定）。

## v1.3.1 — 2026-11-28

光标边界二选一（精确 / 保守）+ 布局编辑器拖拽重做 + 版本号规则。

方案见 [docs/design/14](docs/design/14-cursor-boundary-and-layout-fix.md)。

## v1.3.0 — 2026-11-28

光标图像越界的根因修复 + 副屏自由布局（拖拽 / 缩放）+ 设置窗口重构（左侧菜单 + 右侧内容）。

方案见 [docs/design/13](docs/design/13-cursor-boundary-and-layout.md)。

## v1.2.0 — 2026-11-28

修设置保存崩溃 + 光标越界漏进副屏 + 任务栏空白窗口。

## v1.1.0 — 2026-11-28

Token Plan 用量插件（宿主代持密钥 + 多 provider 分块）。方案见 [docs/design/12](docs/design/12-token-usage-plugin.md)。

## v1.0.0 — 2026-11-21

**首个公开发布版本**（GitHub Releases）。v1 范围（M1–M14）全部落地并实测通过：
接管闭环（光标裁剪 + 窗口守卫 + 置顶容器）、过界手势、插件机制（导入/排序/卸载）、壁纸层、
开机自启、开发模拟模式 / 视频壁纸、插件生态、副屏场景、网页壁纸、场景定时切换、产品化收尾、
多副屏选择器 + 宿主应用窗口搬运、真机回归 + 接管健壮性、副屏交互去误触、发布收尾。
架构见 [docs/design/01](docs/design/01-v1-architecture.md)。
