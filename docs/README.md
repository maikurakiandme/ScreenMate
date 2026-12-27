# ScreenMate 文档索引

> 本文件是 `docs/` 的入口。**规则**：改文档前先在这里确认状态；
> 新增文档要在这里登记一行；文档被取代时移入 [archive/](archive/)，不要留在现行目录里冒充有效结论。

## 状态标记

| 标记 | 含义 |
|---|---|
| **现行** | 当前有效，是这个主题的权威说明 |
| **部分现行** | 主体有效，但有部分内容已被后续方案取代（文件头会写明哪部分失效） |
| **历史** | 决策过程或调研记录，结论已被别的文档取代，**不要照着做** |

## 设计文档（`docs/design/`）

按主题分组，编号即创建顺序（编号大 = 晚）。

### 架构与产品

| 编号 | 文档 | 状态 | 一句话 |
|---|---|---|---|
| 01 | [v1 架构设计](design/01-v1-architecture.md) | 现行 | 架构总览、状态机、目录结构、**实现进度**（M1–M16 的逐轮记录） |
| 08 | [产品化收尾](design/08-productization.md) | 现行 | 首次运行引导、错误提示人话、日志、本地打包 |
| 09 | [多副屏选择器 + 宿主应用窗口搬运](design/09-multi-display-and-hosted-app.md) | 部分现行 | 副屏身份与选择器（现行）；「宿主应用窗口搬运」已被 [41](design/41-hosted-app-mode.md) 取代 |
| 11 | [自动更新（Velopack + GitHub Releases）](design/11-auto-update.md) | 现行 | 更新链路、**进程生命周期约定**（`--update-now` 必须退出进程等） |
| 30 | [发版流程](design/30-release-process.md) | 现行 | 打包 → tag → Release → 本机增量升级实测；六个坑 + 检查清单 |
| 31 | [设置保存：写时复制草稿 + 变更判定下沉](design/31-settings-draft-and-change-plan.md) | 现行 | 保存走草稿（写盘失败不污染生效值）；变更判定下沉 Core；**修「换副屏后接管不迁移」** |
| 32 | [2026-12-04 review 后的加固](design/32-review-2026-12-hardening.md) | 现行 | 引擎并发锁 / 控制器重入保护 / WebView2 导航守卫 + CSP / 设置唯一写入口 / 插件排序唯一实现 / 门禁与发版脚本；**含每条的不变式与回归网** |
| 41 | [托管模式（应用「钉」副屏）](design/41-hosted-app-mode.md) | 现行 | 2026-12-12 重做：按应用托管（含新窗口）、保持大小挪屏、与接管互斥；**旧版抢 z 序方案废弃**（托盘无响应 bug 根源） |
| 44 | [网络壁纸 v2：国内来源 + 黑屏根因 + 刷新链路](design/44-network-wallpaper.md) | 现行 | 必应 cn UHD + 小鸟壁纸三个静态分类；动态资源服务取代虚拟目录 remap；图片校验 / 兜底缓存 / 立即刷新 |
| 45 | [智能卡片底色 + 低不透明度文字保护](design/45-smart-card-color.md) | 现行 | 外观新增「智能卡片底色」：壁纸取色 → 深色玻璃色调 + 文字 / 描边适配；不透明度下限 0% + 低透明度文字阴影 |
| 48 | [官方皮肤「舷窗」（驾驶舱模式）](design/48-cockpit-skin.md) | 现行 | 官方内容预设「舷窗」：四个内置插件驾驶舱皮肤（skin = `cockpit`）、两侧仪表面板 + 中间留空风景的布局、场景快照扩展（皮肤 / 外观 / 布局 / 保留壁纸）、`ctx.appearance.skin` 契约 |

### 插件体系

| 编号 | 文档 | 状态 | 一句话 |
|---|---|---|---|
| 42 | [插件规范（v1）](design/42-plugin-standard.md) | 现行 | **插件规范唯一权威**：manifest / 能力白名单 / 动态响应与弹性布局 / 主题与深浅色 / 安全边界 / 门禁 |
| 02 | [插件 API v1](design/02-plugin-api-v1.md) | 现行 | **契约文档**（插件作者视角）：manifest、生命周期、数据桥、托盘通道、主题（规范冲突以 42 为准） |
| 03 | [插件管理](design/03-plugin-management.md) | 现行 | 导入 / 排序 / 卸载 |
| 04 | [插件生态](design/04-plugin-ecosystem.md) | 部分现行 | `net.fetch` 契约与安全边界、插件模板与打包导入（现行）；内置插件清单已过时（现行 5 个，以 42 为准） |
| 12 | [Token Plan 用量插件](design/12-token-usage-plugin.md) | 现行 | 宿主代持密钥 + 7 家国内厂商 + 配额账本 / 配速条（v2.1.0）+ 设置页密钥只列在用、下拉框添加（v2.2.0）；卡片/托盘统一按小时·天时间刻度 + 本机走时钟（v2.3.0） |
| 29 | [托盘信息区回退到系统 tooltip](design/29-tray-tooltip-fallback.md) | 现行 | 托盘展示层的**当前实现**；内容模型与插件通道沿用 25 的设计 |
| 33 | [系统监控插件（GPU / 温度 / 风扇）](design/33-system-monitor-plugin.md) | 现行 | 各指标的数据源分工（DXGI / PDH / nvidia-smi / WMI）、LUID 关联键、采样不卡 UI、v2.1 遥测车道 + 每条指标自己的趋势 |
| 43 | [天气插件（全量信息 + 场景动画）](design/43-weather-plugin.md) | 现行 | 天气 app 级信息面（实况/逐时/7 天/空气/天文/天光弧/天气简报）、IP 自动定位 + 多地点、纯 CSS 分层天气场景（颜色来自 `theme.providers`）、响应式降级链与验证清单 |
| 46 | [时钟 + 月历合并为「时间」插件（日期海报 / 节日 / 农历）](design/46-clock-calendar-enhancements.md) | 现行 | 月历并入 clock 并改名「时间」：`style` = poster（默认）/ flip / minimal；日期海报、农历年表、节日 / 公休日、年度进度；月历插件已删除 |
| 47 | [默认仪表盘（默认布局 / 默认外观 / 恢复默认）](design/47-default-dashboard.md) | 现行 | 全新安装的内置 5 插件自由布局（标准 L7 / 紧凑 C 两套像素公式，CSS 视口自适应）、默认外观 76% / 30px / 外框线开 / 智能底色开、默认壁纸 BingDaily（仅首装）、设置页「恢复默认仪表盘」事务化重置与 sysmon 2.1.1 配套修正 |

### 接管与光标

| 编号 | 文档 | 状态 | 一句话 |
|---|---|---|---|
| 10 | [接管健壮性](design/10-takeover-robustness.md) | 现行 | 跨 DPI 搬运、窗口守卫、光标四层约束 |
| 13 | [光标边界 · 副屏布局 · 设置窗口重构](design/13-cursor-boundary-and-layout.md) | 现行 | v1.3.0：光标内缩根因、自由布局、设置窗口重构 |
| 14 | [光标边界二选一 · 布局编辑器重做](design/14-cursor-boundary-and-layout-fix.md) | 现行 | v1.3.1：精确/保守二选一、拖拽重做、**版本号规则** |
| 21 | [接缝裁剪光标](design/21-seam-clipped-cursor.md) | 现行 | **光标碎片的现行解法**：位图接缝侧裁透明 + 位置不变式 |
| 34 | [虚拟接缝（空洞）](design/34-virtual-seam-gap.md) | 部分现行 | **几何成立但不可程序化实现**：现代 Windows 不允许程序化改显示的横向位置 → 降级为手动可选；含 `SetDisplayConfig` 原型/结构体尺寸等实测知识 |
| 35 | [可见性感知的接缝内缩](design/35-cursor-visibility-aware-inset.md) | 现行 | **死区（接缝处一个鼠标宽够不到）的根因与修法**：位置内缩只补偿“真正会被画出来”的墨迹；应用隐藏光标时内缩 = 0 |
| 36 | [接缝的最终取舍](design/36-seam-cursor-guard.md) | 部分现行 | 「不动系统的前提下只剩死区 ↔ 漏出一个取舍」——**前提已被 37 推翻**（不需要动系统，只需挪副屏位置）；自绘接管绘制权已被历史实验证伪的结论仍有效 |
| 37 | [无接缝布局](design/37-seam-free-arrangement.md) | 现行 | **死区与碎片同时归零**：接管模式下把副屏挪到「主屏 + 墨迹净空」之外（只需改纵向）→ 主屏四条边外侧不属于任何显示器 → 光标越界墨迹无处可画；只读探针已实测 Windows 接受该布局；含 CCD 结构体真实布局（MODE 64/16、PATH 72） |
| 22 | [拓扑变化统一处理](design/22-topology-change-and-auto-takeover.md) | 现行 | 热插拔自动接管、拔屏残留清理、主屏切换迁移 |

### 界面与稳定性

| 编号 | 文档 | 状态 | 一句话 |
|---|---|---|---|
| 23 | [布局编辑器：网格底纹 + 吸附 + 对齐/分布/撤销](design/23-layout-editor-grid-snap.md) | 现行 | 编辑器交互规格 + 前端纯算法模块约定 |
| 26 | [渲染目标死掉：自愈与异常提醒节流](design/26-render-failure-recovery.md) | 现行 | 异常节流、换窗口自愈、旧 WebView2 消息丢弃 |
| 28 | [GDI 对象泄漏](design/28-gdi-object-leak.md) | 现行 | `GetIconInfo` 泄漏 → 17 分钟打满 10000；修法与看门狗 |
| 15 | [对抗式代码审查与加固](design/15-adversarial-review-2026-11.md) | 现行 | SSRF、插件身份不可信、并发写入、CI 与规范落地 |
| 38 | [Fluent 视觉语言](design/38-fluent-visual-language.md) | 部分现行 | 第一轮 token 化的**过程记录**；「现在必须怎么做」以 [40](design/40-fluent-design-standard.md) 为准。实锤知识（`SPI_GETACCENTCOLOR` 不存在、画刷冻结、`FontWeight` 资源类型、TextBlock 默认前景）仍有效 |
| 39 | [界面视觉审查与整改方案](design/39-visual-audit-and-refresh.md) | 部分现行 | 设置窗口结构重做的**过程记录**（SettingsCard / 行基元 / 控件模板的坑）；规范以 [40](design/40-fluent-design-standard.md) 为准 |
| 40 | [Fluent 设计规范](design/40-fluent-design-standard.md) | 现行 | **设计系统的唯一权威**：官方 ramp / alias 对齐、产物生成、配色 / 排版 / 图标 / 间距 / 材质 / 动效 / 可访问性、组件清单、三道门禁、扩展登记流程 |

### 副屏内容

| 编号 | 文档 | 状态 | 一句话 |
|---|---|---|---|
| 05 | [副屏场景](design/05-dashboard-scenes.md) | 现行 | 场景 = 内容预设快照；**设置入口并进「显示」页**（2026-12-11） |

## 调研记录（`docs/research/`）

| 编号 | 文档 | 状态 | 一句话 |
|---|---|---|---|
| 00 | [技术调研清单](research/00-research-backlog.md) | 现行 | 全部 R 项已收敛；R8 隔离已落地（每插件独立源 iframe） |
| 01 | [单屏假象的实现路径](research/01-single-screen-illusion.md) | 历史 | 兼容模式 / 专业模式两条路线的对比（专业模式已作废） |
| 02 | [副屏内容、插件体系与技术栈](research/02-content-plugins-stack.md) | 历史 | 技术栈选型原文（结论：.NET 10 + WPF + WebView2） |
| 03 | [无外接屏时的开发调试方案](research/03-headless-debugging.md) | 现行 | dev-sim 双轨制；B 轨（虚拟显示器驱动）**未采纳** |
| 05 | [真机回归记录](research/05-real-screen-regression.md) | 现行 | 混合 DPI 环境的回归清单与结果 |
| — | [回归原始报告](research/regression-reports/README.md) | 现行 | 每次真机回归跑出来的断言表（`.pi/` 不进版本库，有价值的要归档到这里） |
| 07 | [真机回归清单：v1.6.0 之后](research/07-regression-checklist-v1.7plus.md) | 现行 | **手动回归清单**：脚本覆盖不到的部分逐条列出（手工步骤 + 通过标准） |
| 06 | [光标跨屏溢出调研](research/06-cursor-spill-across-monitors.md) | 现行 | MPO 硬件光标平面的根因分析 |
| 09 | [覆盖率基线与补测优先级](research/09-coverage-baseline.md) | 现行 | 2026-12-21 实测 90.3%（数字以 `-Coverage` 当场输出为准）；补测优先级（NetProxy 安全边界第一）与合理盲区清单 |
| 10 | [规模化到 100 张插件卡片](research/10-scale-to-100-plugins.md) | 现行 | 100 卡 + 全局光效 + 4K@60 的架构评估与改造方案：单次模糊、Shadow DOM 隔离、SDK v2 批量桥、托管定时器、光效层、动画预算 |

## 归档（`docs/archive/`）

已被取代的方案与决策历史。**保留是为了不重复踩坑，不要照着实现。**
清单见 [archive/README.md](archive/README.md)。

2026-12-11 新增归档：

| 文档 | 状态 | 说明 |
|---|---|---|
| [07 场景定时自动切换](archive/07-scene-schedule.md) | **已退役** | 「定时切换场景」功能整体删除（用户决定没必要） |
| [16 插件供给侧闭环](archive/16-plugin-supply.md) | **部分退役** | 随包示例插件删除；打包工具 / 模板 / 插件目录仍然有效 |

2026-12-19 新增归档（插件市场整体删除）：

| 文档 | 状态 | 说明 |
|---|---|---|
| [11 插件市场：GitHub 当后端](archive/11-plugin-market.md) | **已退役** | 插件市场功能整体删除；§六 R8 隔离仍现行 |

2026-12-12 新增归档（壁纸只留图片 / 文件夹轮播，视频与网页壁纸整体删除）：

| 文档 | 状态 | 说明 |
|---|---|---|
| [06 网页壁纸](archive/06-web-wallpaper.md) | **已退役** | 网页壁纸功能整体删除；虚拟主机挂素材目录的做法仍有效 |
| [04 视频壁纸解码管线选型](archive/04-video-decode-pipeline.md) | **已退役** | 视频壁纸功能整体删除；实测数据留作将来视频类内容的参考 |
| [08 网络壁纸来源选型](archive/08-network-wallpaper-sources.md) | **已被 44 取代（2026-12-18）** | [44 网络壁纸 v2](design/44-network-wallpaper.md) |

## 给使用者与插件作者的文档

| 文档 | 面向 | 内容 |
|---|---|---|
| [README.md](../README.md) | 使用者 | 安装、托盘、接管模式、副屏操作 |
| [docs/plugin-catalog.md](plugin-catalog.md) | 插件作者 | 现成插件清单、怎么装、怎么把自己写的插件发出去、托盘通道用法 |
| [CHANGELOG.md](../CHANGELOG.md) | 所有人 | 已发布版本的变更记录 |
| [AGENTS.md](../AGENTS.md) | 开发者（**规范**） | 必须遵守的约束、验证命令、目录约定 |

## 发版

- [docs/releases/](releases/README.md) —— 每次发版的**用户向说明**存档（GitHub Release 上显示的就是它）。
- [docs/design/30-release-process.md](design/30-release-process.md) —— 发版流程与六个坑。
