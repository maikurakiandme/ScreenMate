# 03 无外接屏时的开发调试方案

> 结论先行：**双轨制**。
>
> - **A 轨（今天就能做，零系统改动）**：在 ScreenMate 内置「开发模拟模式」——注入一块**模拟副屏**（假拓扑）+ 容器**窗口化预览** + 可手动**模拟插拔**事件。覆盖接管状态机、仪表盘/插件/壁纸/数据桥/设置等 90% 的开发面。
> - **B 轨（需要你批准，属红线：安装驱动）**：装一个**虚拟显示器驱动**（首选 Easy Virtual Display v0.2.0，内置 Parsec VDD 驱动，一键安装、运行时增删屏，且 v0.2.0 起支持「在窗口里查看虚拟显示器」并可交互）。系统把它当**真副屏**，于是 `WM_DISPLAYCHANGE`、光标裁剪、过界手势、窗口守卫、混合 DPI 全链路可真机验证。
> - **不推荐**：spacedesk（同机直连已失效、需第二台设备）、Hyper-V/虚拟机（驱动要装在客户机里，反而更绕）、MTT VDD（UMDF 自签根证书，Win11 ARM 有已知签名问题）、微软官方 IddCxSampleDriver（要 WDK + 测试签名 + 关 Secure Boot，最重）。**最省事的兜底**：回家接真屏，或插一个 HDMI 欺骗器（¥20）当假副屏。

---

## 1. 问题定义

ScreenMate 的核心链路依赖**真实第二块显示器**：

| 依赖点 | 代码位置 | 无副屏时的表现 |
|---|---|---|
| 拓扑枚举（主屏/副屏矩形） | `Win32DisplayTopology` | 副屏列表为空 |
| 接管准入（`HasSecondary`） | `TakeoverController.EnterAsync` | 直接拒绝接管 |
| 副屏容器定位（`SetWindowPos` 物理像素） | `ScreenContainerWindow` | 无容器可上屏 |
| 热插拔事件（`WM_DISPLAYCHANGE`） | `ScreenContainerWindow.WindowProc` | 事件不发生 |
| 光标裁剪 / 过界手势 | `CompatDisplayEngine` + `InputModeWatcher` | 无从验证 |
| 窗口守卫（越界窗口搬回） | `WindowGuard` | 无从验证 |

也就是说：**没有副屏时，接管链路的入口就被堵住了**，仪表盘/插件虽然能写，但没有承载它的窗口。

调试必须分清两类目标：

- **内容开发**（仪表盘、插件、壁纸、数据桥、设置）→ 只需要「一块能显示、能交互的仪表盘画面」。
- **接管链路验证**（裁剪、手势、守卫、热插拔、置顶、混合 DPI）→ 必须是**系统眼中的真副屏**。

A 轨解决第一类 + 部分第二类（状态机层面），B 轨解决第二类。

---

## 2. 方案对比

| 方案 | 内容开发 | 接管链路（真副屏） | 能否看到副屏画面 | 系统改动 | 结论 |
|---|---|---|---|---|---|
| **A. 应用内模拟模式** | ✅ 完整 | ⚠️ 仅状态机/坐标逻辑 | ✅ 容器窗口化预览在主屏 | 无 | **立即做** |
| **B. Easy Virtual Display v0.2.0**（Parsec VDD） | ✅ | ✅ | ✅（v0.2.0「查看画面」窗口，可交互） | 装驱动（UAC 一次） | **推荐，需你批准** |
| B'. MTT Virtual Display Driver 25.7.23 | ✅ | ✅ | 需第三方抓屏 | 装驱动 + 自签根证书 | 备选（ARM 有已知问题） |
| B''. 微软 IddCxSampleDriver | ✅ | ✅ | 需自己抓屏 | WDK + 测试签名 + 关 Secure Boot | 太重，弃 |
| C. spacedesk | ✅ | ✅ | ✅（手机/平板当屏） | 装驱动 + 第二台设备 | 你人在外面，不可行 |
| D. Hyper-V 虚拟机里跑 | ✅ | ✅ | ✅ | 驱动装进虚拟机 | 开发要跑在虚拟机里，成本高 |
| E. HDMI 欺骗器 | ✅ | ✅ | ❌（欺骗器无输出） | 需硬件 | 回家后兜底 |
| F. 今晚回家接真屏 | ✅ | ✅ | ✅ | 无 | 最省事，等回家 |

---

## 3. A 轨：应用内「开发模拟模式」设计

### 3.1 拓扑层

新增 `ScreenMate.Core/Display/SimulatedDisplayTopology.cs`：包装真实拓扑，可注入一块**模拟副屏**。

```
真实拓扑 (Win32DisplayTopology)
   └─ SimulatedDisplayTopology
        · Primary          → 真实主屏（物理像素）
        · SecondaryScreens → 模拟开启时 = [主屏右侧的 1920x1080 假屏]；关闭时 = 真实副屏
        · Changed 事件     → 模拟插拔时触发，等价于热插拔
```

模拟副屏坐标取 `primary.Right` 处，因此和真副屏的坐标语义一致（容器定位、守卫搬移算法都能按真实几何跑）。

### 3.2 容器层

模拟副屏在物理上不存在，把容器真放到那个坐标会**跑到屏幕外看不见**。因此模拟模式下容器切**窗口化预览**：

- 位置：主屏居中，尺寸 = 模拟副屏尺寸按主屏可用空间等比缩放（例：1920x1080 → 1584x891）；
- 形态：普通可缩放窗口（非置顶、进任务栏），可直接用鼠标点插件；
- 标题栏写明「开发预览：模拟副屏 1920x1080 @ (2880,0)」，避免与真实接管混淆；
- 接管状态机、容器上屏/撤下、壁纸层、数据桥全部照常走真实代码路径。

### 3.3 交互入口

- CLI：`ScreenMate.App.exe --dev-sim`（启动即进模拟模式）；`--dev-sim-side <摆位>` 指定模拟副屏摆位（right / left / top / bottom / 四角斜接，2026-11-29 新增，验证任意拼接方向的接缝几何）
- 托盘右键菜单：「开发：模拟副屏（无外接屏调试）」可勾选切换 → 触发 `Changed` → 走 `HandleDisplayLost/Restored` 分支，能直接验证降级与自动恢复。

### 3.4 覆盖与不覆盖

**覆盖**：接管状态机（进入/退出/降级/恢复）、容器上屏撤下、仪表盘前端、插件加载与生命周期、数据桥、壁纸层、设置、模拟插拔事件。

**不覆盖**（必须靠 B 轨）：真实 `WM_DISPLAYCHANGE` 链路、光标裁剪的实际边界、过界手势在真副屏上的移动、窗口守卫在真副屏上的搬移、混合 DPI、置顶竞争。

---

## 4. B 轨：虚拟显示器驱动（需批准）

### 4.1 首选：Easy Virtual Display（EVD）

- 仓库：<https://github.com/KtzeAbyss/Easy-Virtual-Display>
- 版本：**v0.2.0（2026-10-16）** 正式版、v0.2.1-beta.1（2026-10-18）
- 形态：Tauri 2 桌面应用，**内置驱动**，UAC 一点即装；支持运行时增删最多 8 块虚拟屏、每屏独立分辨率/刷新率/朝向、自定义模式、指定 GPU（Auto/NVIDIA/AMD）
- 底层驱动：Parsec VDD（`Root\Parsec\VDA`），来源 <https://builds.parsec.app/vdd/parsec-vdd-0.45.0.0.exe>，可静默安装 `parsec-vdd-0.45.0.0.exe /S`
- **v0.2.0 新增「查看画面」**：每块虚拟屏一个按钮，像虚拟机窗口一样在本机窗口里显示并操作该屏（鼠标键盘注入，Ctrl+Alt+G 释放）→ **这正好补上「副屏看不见」的最后一块**
- 命令行：`evdctl ensure --key screenmate --wait` / `evdctl release --key screenmate` / `evdctl status` → 可以把「创建/销毁虚拟副屏」挂进 ScreenMate 的调试脚本，实现**自动化的热插拔回归**

注意：Parsec VDD 需要外部进程周期 ping 驱动，否则虚拟屏约 1 秒后被拔掉；EVD 应用常驻托盘即可满足。

### 4.2 备选：MTT Virtual Display Driver

- 仓库：<https://github.com/VirtualDrivers/Virtual-Display-Driver>（最新 25.7.23 beta，带「Virtual Driver Control」控制端，可运行时增删屏）
- 驱动是 **UMDF**（用户态 DLL），不触发内核签名强制，但需导入自签根证书；Win11 ARM 已知签名问题（issue #465），x64 无碍
- 缺点：没有「窗口内查看虚拟屏」的现成功能，需要另配抓屏（OBS Display Capture / DXGI 抓屏）

### 4.3 为什么不选其他

- **微软官方 IddCxSampleDriver**：官方最权威，但要 WDK 编译 + 测试签名（`bcdedit /set testsigning on`，UEFI/Secure Boot 机器还得先关 Secure Boot 并重启）——开发机上加这些风险不值当。
- **spacedesk**：官方文档与社区反馈显示**同机客户端直连已失效**（需路由绕行），且你这趟人在外面，没有第二台设备可当屏。
- **Hyper-V / 虚拟机**：IddCx 驱动装在客户机里，等于把开发环境搬进虚拟机，收益不抵成本。
- **显示器欺骗器（HDMI dummy）**：便宜可靠，但无画面输出，只解决「拓扑」，不解决「看得见」。

---

## 5. 落地计划

| 步骤 | 内容 | 依赖 | 状态 |
|---|---|---|---|
| 1 | `SimulatedDisplayTopology`（Core，可单测） | 无 | 已实现 |
| 2 | `IDisplayTopology` 增加 `Refresh()` / `Changed` 事件 | 无 | 已实现 |
| 3 | 容器窗口化预览模式 | 无 | 已实现 |
| 4 | `--dev-sim` CLI + 托盘「模拟副屏」开关 | 无 | 已实现 |
| 5 | 单元测试（模拟拓扑开关、插拔事件） | 无 | 已实现 |
| 6 | 安装 EVD + Parsec VDD（**需你批准**） | 系统改动 | 不再需要（未装驱动，改用真机回归，见 05） |
| 7 | 用 EVD 虚拟屏跑真实接管链路回归（裁剪/手势/守卫/热插拔） | 第 6 步 | 已由真机回归覆盖（见 05） |
| 8 | 回归完成后视需要保留/移除模拟模式 | — | 已决定：**保留**（随 v1 发布，托盘「开发：模拟副屏」） |

---

## 6. 待验证清单（真副屏环境，2026-11-18 已全部验证通过）

> 结论：**真机回归已完成**，结果与数据见 docs/research/05-real-screen-regression.md，
> 回归脚本：`tools/regression/real-screen-regression.ps1`。下面这份清单保留作对照。

1. 枚举到副屏，坐标与设置一致（实测 `\\.\DISPLAY6` @ 2880,381 2560x1080）；
2. 接管后容器精确覆盖副屏（物理像素相等）；
3. 光标裁剪生效：回读 GetClipCursor == 主屏矩形；外部解除后 0.26s 内恢复；
4. 按住 Alt 过界：光标可进入副屏（手感项，人工确认）；
5. 窗口守卫：把窗口拖到副屏区域，0.5s 内搬回主屏且尺寸不变；
6. 拔线：容器撤下 + 释放裁剪 + 进入降级态；
7. 插线：自动恢复接管，容器像素级复位；
8. 混合 DPI（主 200% + 副 100%）下容器定位准确，跨 DPI 搬运尺寸不失真。

---

## 7. 参考

- Easy Virtual Display：<https://github.com/KtzeAbyss/Easy-Virtual-Display> ｜ Releases：<https://github.com/KtzeAbyss/Easy-Virtual-Display/releases>
- Parsec VDD（独立实现 + 驱动说明）：<https://github.com/nomi-san/parsec-vdd>
- Parsec 官方 VDD 说明：<https://support.parsec.app/hc/en-us/articles/32381178803604-VDD-Overview-Prerequisites-and-Installation>
- MTT Virtual Display Driver：<https://github.com/VirtualDrivers/Virtual-Display-Driver>
- 微软 IDD 模型概述：<https://learn.microsoft.com/windows-hardware/drivers/display/indirect-display-driver-model-overview>
- 微软 IddSample（官方 IDD 样例）：<https://github.com/Microsoft/Windows-driver-samples/tree/main/video/IndirectDisplay>
- 测试签名与 Secure Boot：<https://learn.microsoft.com/windows-hardware/drivers/install/test-signing>
