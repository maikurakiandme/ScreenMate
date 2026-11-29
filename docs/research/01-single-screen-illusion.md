# 01 单屏假象的实现路径（R1 调研报告）

> 状态：调研完成，**结论已确认**（R1 = 兼容模式一路，2026-11-18 用户确认）。依据：微软官方文档 + 现有开源/商业项目。文中「路径 A/B/D」对应 backlog R1 的候选路径 1/2/3（路径 C 为调研中新归纳的变体）。
> **2026-11-18 更新**：本文的「专业模式（路径 D）」路线已随「只支持一块外屏」决策整体作废，
> 现在只做兼容模式（路径 A）。本文保留为调研历史，结论以 docs/research/00 与 AGENTS.md 为准。

## 结论

1. **「真·单屏假象」有一条微软官方支持的路**：Windows 10 2004+ 的 **Specialized Display**（设置里的「Remove display from desktop」）+ **Windows.Devices.Display.Core 自定义合成器**。显示器被摘出 Windows 桌面，DWM 不再管理它——鼠标物理上无法进入、其他应用无法在上面开窗、壁纸/任务栏/图标都不延伸。系统级实现，无注入、不报毒。代价：**仅限 Enterprise / Pro for Workstations / IoT Enterprise 版本**，且我们必须自己实现一个「合成器」（不能用普通窗口），宿主第三方应用窗口需改为「抓取贴图」。
2. **消费级系统（Home/Pro）用「温和版」兜底，核心诉求完全成立**：光标裁剪（ClipCursor）+ 窗口守卫 + 副屏置顶容器。「鼠标不越界、副屏只显示我们的内容」可 100% 做到；残余缺口（键盘移窗等）可用守卫逻辑补掉。有成熟先例：Dual Monitor Tools（开源）、Actual Tools 的「Lock Mouse in Monitor」（商业）。
3. **原路径 2（全进程 API Hook）建议放弃**：被路径 D（保真度更高、无侵入）和路径 A（风险低、成本低）两头挤压。它只在「消费级系统 + 追求彻底假象」这一窄区间有价值，却要背负进程注入、杀软误报、反作弊冲突、跨版本维护四座大山。API 清单已摸清（见附录），留档备用即可。
4. **产品架构建议：双引擎 + 引擎无关的内容层**。v1 先做「兼容模式」（路径 A，覆盖所有 Windows 版本，含宿主应用窗口功能），v2 增加「专业模式」（路径 D，检测到支持的系统自动解锁）。插件/内容渲染管线做成引擎无关，两个引擎只是不同的「输出后端」。

## 需求再解读

- **真实诉求**是「鼠标不意外滑出主屏 + 副屏只显示我指定的内容」；「让所有软件认为只有一个屏幕」是为达成它设想的机制。机制可以换，诉求不能丢——评估路径时以真实诉求为准绳。
- **调研中发现一个隐藏需求**：副屏内容的**鼠标交互**（点击插件、操作宿主应用）。两条路径都不天然支持（A 裁剪了光标，D 的显示器根本不接收输入），需要单独设计「过界」手势或输入转发。已列为 R6，直接影响插件 API 设计。

## 路径 A：温和版 — 光标裁剪 + 窗口守卫 + 置顶容器

### 做法

- **鼠标**：`ClipCursor` 把光标限制在主屏矩形（`GetMonitorInfo` 的 `rcMonitor`）。官方语义：裁剪区内 `SetCursorPos` 和鼠标移动都会被系统自动钳制（[MSDN: ClipCursor](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-clipcursor)、[MSDN: SetCursorPos](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setcursorpos)）。
- **看门狗**：裁剪可能被其他程序释放（全屏切换、VMware/VirtualBox 鼠标捕获、远程桌面工具），实践做法是定时重申裁剪 + 可选低级鼠标钩子（`WH_MOUSE_LL`）兜底。业界先例 DDMM 就是定时重裁剪并计划改全局钩子（[DDMM](https://ddmm.sourceforge.net/)）；也有开发者遇到「ClipCursor 成功但实际无效」，靠低级钩子里重申解决（[Stack Overflow](https://stackoverflow.com/questions/12015200/clipcursor-succeeds-but-effectively-does-nothing)）。
- **副屏容器**：全屏无边框置顶（`WS_EX_TOPMOST`）窗口覆盖副屏，壁纸/任务栏/图标全部被盖住，内部承载插件、图片、动态壁纸。注意任务栏也是 topmost，需保证我们的窗口压在其上（周期性 `SetWindowPos` 提升或监听前台事件重排）。
- **窗口守卫**：`SetWinEventHook` 监听 `EVENT_SYSTEM_MOVESIZEEND` / `EVENT_OBJECT_LOCATIONCHANGE`，检测到任何普通窗口越过到副屏就搬回主屏。覆盖两种漏网之鱼：`Win+Shift+方向键` 移窗（shell 级键盘操作，光标裁剪管不到）和应用启动时恢复到「记忆中的副屏位置」。
- **宿主应用**：指定的应用窗口是真实窗口，移到副屏并置于容器之上即可（注意守卫要放行宿主窗口）。

### 先例

- [Dual Monitor Tools](https://dualmonitortool.sourceforge.net/dmt_cursor.html)（开源，C#）：光标锁定到指定屏 + 「粘滞阻力」模式，运行多年。
- [Actual Tools「Lock Mouse in Monitor」](https://www.actualtools.com/windowmanager/help/features/lockmouseinmonitor.php)（商业）：hard/soft 两档锁屏，hard 档就是我们接管模式的形态。
- UltraMon（商业）：「Lock to primary monitor」鼠标锁 + 热键禁用/启用副屏（启用时把窗口还原原位——即「窗口守卫」的逆操作，佐证守卫思路）。
- Windows 本身没有「锁屏到单显示器」的内置功能（[Lifewire](https://www.lifewire.com/lock-mouse-to-one-monitor-5193805)），这正是本产品的存在空间。

### 覆盖与缺口

| 诉求 | 覆盖情况 |
|---|---|
| 鼠标不越界 | ✅ ClipCursor（看门狗保底） |
| 副屏只显示我们的内容 | ✅ 置顶容器全覆盖 |
| 应用不把窗口放到副屏 | ✅ 鼠标够不到 + 守卫搬回（键盘直移也拦） |
| 最大化/弹窗按单屏行为 | ⚠️ 基本成立（窗口从不落在副屏，行为自然按主屏算）；未逐项验证 |
| 应用「认为」只有一块屏 | ❌ 不成立——API 看到的仍是双屏（但影响已被上面各行消解） |

### 已知风险与工程细节

- ClipCursor 的裁剪是**系统级但可被任何进程解除**——必须看门狗；与 VMware/VirtualBox 窗口模式鼠标捕获等「自己管理裁剪」的软件存在冲突，需实测。
- topmost 层级竞争（任务栏、开始菜单、通知）；副屏 DPI 与主屏不一致时容器渲染按副屏 DPI。
- 睡眠唤醒、显示器热插拔后需重建容器并重申裁剪（`WM_DISPLAYCHANGE` / `RegisterDisplayConfigNotification`）。
- 全屏游戏（主屏）自带 ClipCursor 与我们不冲突（都往主屏裁）。

## 路径 B：全进程 API Hook（建议放弃，留档备用）

### 做法与先例

对所有进程注入 DLL，hook 显示查询类 API，让它们只「看见」主屏。**这在现实中是成熟做法**，先例都在修同一个问题：

- [star-ocean-6-multi-monitor-fix](https://github.com/Drahsid/star-ocean-6-multi-monitor-fix/blob/refs/heads/master/dxgi_proxy.cpp)（游戏多屏修复，dxgi 代理注入）：hook `EnumDisplayMonitors`、`GetMonitorInfoA`、`GetSystemMetrics`、`MonitorFromPoint`、`MonitorFromWindow`。
- [DxWnd](https://github.com/DxWnd/DxWnd.reloaded/blob/master/build/readme-relnotes.txt)：内置「Hide Multi Monitor configuration flag」（用于 Dream Aquarium 等）。
- [VanillaMultiMonitorFix](https://github.com/Mates1500/VanillaMultiMonitorFix)（WoW 1.12 修复）、[GetSystemMetricsHook/Win32Hooks](https://github.com/Braasileiro/GetSystemMetricsHook)（ASI Loader 注入）。
- 思杰系瘦客户机方案的多屏重定向钩子组（[ThinList](http://thinmaillist.blogspot.com/2008/10/thin-re-multiple-monitors_29.html)）：`SYSTEMMETRICSHOOK`/`ENUMDISPMONHOOK`/`GETMONINFOHOOK`——**API 清单是已知且有限的**（约 5～10 个）。

### 硬伤

- **注入覆盖面**：`AppInit_DLLs` 在 Secure Boot 下被系统禁用（[MSDN](https://learn.microsoft.com/en-us/windows/win32/dlls/secure-boot-and-appinit-dlls)）；`SetWindowsHookEx` 只覆盖加载 user32 的进程（[m417z](https://m417z.com/Implementing-Global-Injection-and-Hooking-in-Windows/)）。新进程需逐一注入，提权/受保护进程（PPL）进不去——恰是「彻底假象」要求全覆盖的死穴。
- **对抗面**：杀软对注入器普遍报警（EasyHook 作者直言用户态 hook 不能作为安全边界且有 Defender 问题，[EasyHook Tutorial](http://easyhook.github.io/downloads/EasyHook26Tutorial.pdf)）；带反作弊的游戏可能直接崩溃或封号。
- **维护**：Windows 更新、每个新进程形态都可能破坏注入。

### 结论

价值（比 A 更彻底的假象）不足以抵偿成本，且这部分价值被路径 D 免费获得。**不进 v1/v2 路线图**，API 清单留档，仅当 A、D 均不可行时复活。

## 路径 C：显示拓扑层变体（调研中确认基本是死路）

- **C1：把副屏从桌面拓扑摘除后自己画**。摘除本身可行（`SetDisplayConfig`/`ChangeDisplaySettingsEx` 有现成做法，见 [ToggleDisplay](https://github.com/sgrottel/tiny-tools-collection/tree/main/ToggleDisplay)）。但摘除后普通程序画不上去：历史上的「独立显示器」（不挂桌面）可经 GDI `CreateDC`/DirectDraw 访问，微软明确注明**该能力不支持 WDDM 驱动**（[MSDN: Using Multiple Monitors as Independent Displays](https://learn.microsoft.com/en-us/windows/win32/gdi/using-multiple-monitors-as-independent-displays)）——而 Vista 之后所有现代显卡都是 WDDM。摘掉桌面 = 信号不再扫描输出 = 黑屏/休眠。
- **C2：IDD 间接显示驱动**（如 [Virtual-Display-Driver](https://github.com/peacepenguin/Virtual-Display-Driver)）造的是**虚拟**显示器，驱动不了物理面板；且需驱动签名。用途（串流/无头）与我们相反。
- **C3：厂商直显接口**。VR 头显的「Direct Mode」就是绕过桌面直驱显示器，但依赖 GPU 厂商私有接口（[Monado: Direct Mode](https://monado.freedesktop.org/direct-mode.html)；NVIDIA [`VK_NV_acquire_winrt_display`](https://registry.khronos.org/VulkanSC/specs/1.0-extensions/man/html/VK_NV_acquire_winrt_display.html)）。这条路实际是路径 D 的渲染侧实现选项，见下。

## 路径 D：Specialized Display + 自定义合成器（官方支持，产品「专业模式」）

### 它是什么

Windows 10 2004 起，设置中可把任意显示器标记为「specialized」（**Settings > System > Display > Advanced display > 选中显示器 > 打开「Remove display from desktop」**，需管理员，[操作路径](https://www.techbloat.com/how-to-enable-specialized-display-in-windows-11.html)）。被标记的显示器脱离 Windows 桌面，官方文档明列属性（[MSDN: Head-mounted and Specialized Monitors](https://github.com/MicrosoftDocs/windows-driver-docs/blob/staging/windows-driver-docs-pr/display/specialized-monitors.md)）：

- DWM 忽略它——shell 无法延伸（**壁纸、桌面图标、任务栏都不会上去**）；
- **不接收触摸和鼠标输入**——鼠标物理上无法「滑」到这块屏；
- 系统使用期间不会自动点亮它（由接管方点亮）；
- 应用可按访问模型**取得它的独占控制与呈现权**。

微软列举的适用场景原文包括「**显示器完全专用于某个应用、长期不受 Windows 桌面体验干扰**（如专用视频监视器）」（[MSDN: Building a Custom Compositor](https://learn.microsoft.com/en-us/windows-hardware/drivers/display/specialized-monitors-compositor)）——这正是本产品的理想形态：其他软件不是「被骗以为只有一个屏」，而是**物理事实上只有一个桌面屏**。

### 渲染侧：自定义合成器

- 官方 API：**Windows.Devices.Display.Core**（WinRT）：`DisplayManager.TryAcquireTarget` 独占显示器 → `DisplayState` 配模式 → `DisplayTaskPool` 提交帧。与 D3D 互操作经 `IDisplayPathInterop`/表面共享。官方示例：[DisplayCoreCustomCompositor](https://github.com/microsoft/Windows-classic-samples/tree/master/Samples/DisplayCoreCustomCompositor)（C++）。
- 厂商增强：NVIDIA [`configureDdisplay.exe`](https://www.nvidia.com/en-us/drivers/ddisplay-utility/)（R550+）可程序化地把显示器摘出/归还桌面，摘出后可用 [`VK_KHR_display` 式 swapchain 或 WinRT API](https://registry.khronos.org/VulkanSC/specs/1.0-extensions/man/html/VK_NV_acquire_winrt_display.html) 直驱——一条不用手写合成器任务调度的捷径（但绑 NVIDIA）。
- 同行验证：TouchDesigner 社区曾正式提过 [RFE 支持 specialized display](https://forum.derivative.ca/t/rfe-support-windows-specialized-display-feature/276860)；Windows Mixed Reality 头显整条产品线就构建在同一机制上。

### 门槛与限制（决定它当不了唯一引擎）

1. **系统版本**：官方支持范围是 Windows 10 Enterprise / Pro for Workstations / IoT Enterprise（[版本历史](https://github.com/MicrosoftDocs/windows-driver-docs/blob/staging/windows-driver-docs-pr/display/specialized-monitors.md)）；Windows 11 文档记载为 **Enterprise / Pro for Workstations**（[Geek Rewind](https://geekrewind.com/how-to-turn-on-or-off-remove-display-from-desktop-in-windows-11/)）。⚠️ 有出入：NVIDIA 工具标注支持「Windows 11 **Pro**/Enterprise 21H2+」——Win11 专业版是否可用必须实测（见待验证清单 #3），这决定目标用户盘子大小。
2. **不能用软件伪造 EDID 走捷径**：官方明确「Displays may not be designated as HMDs or specialized displays by overriding the EDID in software」（[MSDN](https://learn.microsoft.com/en-us/windows-hardware/drivers/display/specialized-monitors-compositor)）。
3. **合成器是新基建**：无 HWND 可用，内容（WebView、视频、图片）全部渲染到 GPU 表面再扫描输出；帧调度、模式管理自己做。比「开个全屏窗口」重一个量级。
4. **宿主第三方应用方式改变**：别的应用窗口无法存在于这块屏（DWM 不管它），「指定的其他软件」只能**窗口抓取（Windows.Graphics.Capture）+ 贴图合成**，且被宿主应用也吃不到鼠标（显示器无输入）——交互要靠输入转发（R6）。
5. 「不自动点亮」意味着接管/退出时由我们负责显示器的点亮与归还，模式切换要做状态机。

## 对比表

| | A 温和版 | B 全进程 Hook | C 拓扑摘除 | D Specialized |
|---|---|---|---|---|
| 鼠标不越界 | ✅ | ✅ | —（黑屏） | ✅✅（物理无输入） |
| 副屏只显示我们的内容 | ✅（盖住） | ✅（盖住） | ❌ 画不了 | ✅✅（独占） |
| 其他应用「认为」单屏 | ❌ | ✅ | ✅ | ✅✅（事实单屏） |
| 宿主第三方应用窗口 | ✅ 真窗口 | ✅ 真窗口 | ❌ | ⚠️ 抓取贴图 |
| 副屏交互 | ⚠️ 需解锁手势 | ⚠️ 同左 | — | ⚠️ 需输入转发 |
| 系统版本门槛 | 无 | 无 | 无 | Enterprise/工作站版 ⚠️ |
| 杀软/反作弊风险 | 无 | 高 | 低 | 无 |
| 实现成本 | 低 | 高（持续） | — | 高（一次性） |
| 可维护性 | 好 | 差（跟随 Win 更新） | — | 好（官方 API） |

## 建议的产品形态

1. **双引擎，兼容模式先行**：
   - **兼容模式**（路径 A）= 默认引擎，所有 Windows 版本可用，v1 交付：ClipCursor + 看门狗 + 窗口守卫 + 置顶容器 + 宿主窗口管理；
   - **专业模式**（路径 D）= v2，启动时检测系统版本/权限，支持则在设置中解锁；换取真·单屏假象；
   - 路径 B 永久搁置。
2. **内容层与引擎解耦**：插件/壁纸/宿主内容统一渲染到「副屏表面」抽象，引擎只负责输出（A = 全屏 HWND 后端，D = 合成器扫描输出后端）。这是双引擎不返工的关键，直接影响 R3 插件 API 设计。
3. **交互模型先定再写插件 API**（R6）：推荐 v1 副屏以「纯展示」为主 + 少量「过界」交互（如长按修饰键临时解锁光标，兼容模式下实现最简单）。

## 待验证清单（下一步 spike）

> **2026-11-29 核对**：第 1、2、5、6 项已由真机回归验证通过（见 05-real-screen-regression.md）；
> 第 3、4、7 项属于「专业模式（Specialized Display + 自定义合成器）」路线，
> 已随「只支持一块外屏」决策作废，**不再跟进**。本清单保留为调研历史。

1. ClipCursor 看门狗在真实机器上的冲突面（VM 软件鼠标捕获、远程桌面、主流全屏游戏）。
2. 副屏 topmost 层级竞争实测（任务栏/开始菜单/通知弹窗）。
3. **「Remove display from desktop」开关在 Win11 Home/Pro 上是否可用**（NVIDIA 文档与第三方文档矛盾）——决定专业模式的用户盘子，优先实测。
4. 跑通 DisplayCoreCustomCompositor 示例，评估合成器基建真实工作量（帧调度、D3D 互操作、内容管线接入）。
5. 睡眠唤醒 / 显示器热插拔后两种引擎的状态恢复。
6. 混合 DPI 下容器渲染质量。
7. （专业模式）Windows.Graphics.Capture 窗口抓取宿主应用的性能与延迟。

## 参考资料

（正文已逐条内联链接；核心四条：）
- [MSDN: Head-mounted and Specialized Monitors](https://github.com/MicrosoftDocs/windows-driver-docs/blob/staging/windows-driver-docs-pr/display/specialized-monitors.md)
- [MSDN: Building a Custom Compositor App for Head-Mounted and Specialized Monitors](https://learn.microsoft.com/en-us/windows-hardware/drivers/display/specialized-monitors-compositor)
- [MSDN: ClipCursor](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-clipcursor) / [Dual Monitor Tools](https://dualmonitortool.sourceforge.net/dmt_cursor.html)
- [MSDN: Using Multiple Monitors as Independent Displays（WDDM 限制）](https://learn.microsoft.com/en-us/windows/win32/gdi/using-multiple-monitors-as-independent-displays)
