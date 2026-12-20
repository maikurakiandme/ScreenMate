# ScreenMate — 项目规范

> 本文件是本项目的约束文档，所有改动前先读本文件。调整规范时：先改本文档、再改实践。

## 项目是什么

Windows 常驻托盘小工具。外接屏幕时进入「接管模式」：

1. **单屏假象**：让系统和其他软件都认为只有主屏一个屏幕——鼠标不会滑出主屏，窗口不会跑到副屏；
2. **副屏专用**：副屏不黑屏，只显示本软件提供或指定的内容（插件、图片壁纸、指定应用窗口）；
3. **托盘快捷操作**：左键单击切换「接管模式 ⇄ 正常模式」，右键打开设置与其他功能；
4. **插件机制**：支持灵活添加小插件。

## 当前状态

- **阶段**：v1 功能维护期；**当前已发布版本 v1.30.0**（2026-12-19 发布：**功能版**——默认仪表盘：`Core/Settings/DefaultDashboard` 按副屏 CSS 视口生成默认布局（标准 / 紧凑两套几何，竖屏回退网格）+ 默认外观 + 内置 5 插件顺序与启用 + 必应壁纸，首装 `ApplyFresh` 不写盘；设置 → 显示「恢复默认仪表盘」（`SettingsWindow.RestoreDefaultDashboard` 事务化）；卡片默认不透明度 90→76、智能卡片底色默认开（docs/design/47）；sysmon 2.1.1（dense 阈值 430））；
  上一版 v1.29.3 为补丁版——删除插件市场（原方案归档 docs/archive/11-plugin-market.md）；
  更早 v1.29.2 Token 用量密钥管理重做 / v1.29.1 系统监控遥测车道 + Token 配额账本 / v1.29.0 用量 v2.0.0 / 天气 3.5.0 / v1.28.0 时钟极简大字 + 月历农历节日 / v1.27.x 时钟月历拟物重做 / v1.26.0 天气 v8 / v1.25.0 智能卡片底色 / v1.24.0 网络壁纸 v2 / v1.23.x 天气迭代 / v1.20~1.21 插件市场（已删）/ v1.19 R8 隔离与插件规范，
  **更早见 [CHANGELOG.md](CHANGELOG.md)**），
  **开发中的版本号 `1.30.1-dev`**（csproj 里的 `<Version>`）。
  **发布历史不在本文件**——见 [CHANGELOG.md](CHANGELOG.md)；设计文档索引见 [docs/README.md](docs/README.md)。
  （本文件只回答「现在必须遵守什么」，不记录版本流水账。）
- **设计系统**：**规范唯一权威 = docs/design/40**（38 / 39 是过程记录）；token 取值只引用
  `Core/Themes/ThemeRamps.cs`、产物由 `tools/theme-gen` 生成、
  三道门禁（`ThemeTokensTests` / `ThemeArtifactTests` / `tools/check-design.py`）。
  **不做**：文本缩放（Win11 文字大小）——要做等于重排所有行基元，收益低。
- **已交付能力**：接管闭环（光标裁剪 + 窗口守卫 + 置顶容器）、过界手势（长按 Alt 解锁）、
  插件机制（导入/排序/卸载/打包工具/插件目录，包后缀 `.ScreenMate`；**每插件独立源 iframe 隔离**；同 id 导入 = 升级替换 + 失败回滚）、壁纸层（图片 / 文件夹轮播 / 网络壁纸；视频与网页壁纸 2026-12-12 已删）、
  内容预设（场景）一键切换、副屏布局编辑器（拖拽/缩放/吸附/对齐/撤销/**编辑模式下增删插件卡片**）、托盘信息区（系统 tooltip + 插件 `tray.publish` 通道）、
  拓扑热插拔自动接管、Velopack 应用内更新（GitHub Releases）、
  系统监控（CPU/内存/GPU/温度/风扇，v2.1.1 遥测车道 + 每条指标自己的 30 次趋势，docs/design/33）、
  规模化插件运行时（100 卡：容量/自适应/光效/性能档位/暂停状态机，docs/research/10；内置插件 5 个——
  时钟（机械翻页 / 极简大字，docs/design/46）/ 月历（可选节日与公休日、农历显示，docs/design/46）/ 系统监控（遥测车道）/ 天气 / Token 用量（7 家国内厂商 + 配额账本/配速条；设置页密钥只列在用、下拉框添加，docs/design/12））；
  **天气插件（v4 设计 + v5 反馈修正 + v6 风感/风与空气行 + v7 地点列表编辑器 + v8 图表/7天/图标重做 + 交叉淡入淡出 + v9 天光弧/天气简报）**（完整天气面板 + 整卡连续天气场景
  （固定像素粒子瓦片 + 等比 SVG 云 + CSS 动画，场景/天空双槽交叉淡入淡出）+ IP 自动定位 / 多地点（区县级，设置里逐条添加 + 候选搜索；当前地点 = 列表第一项，其余地点竖向最多 2 行轮换、无点击交互）
  + 24h 图内刻度和竖向虚线 + 日出日落小竖线 + 7 天左右式竖向温标条 + 风兜/口罩/水滴/太阳/眼睛/气压表图标，
  docs/design/43 §九/§十/§十一/§十三/§十五/§十六；渲染回归测试 `tests/frontend/weather-plugin.test.mjs`）。
- **架构里程碑**：M1–M16 已落地并实测通过（里程碑索引见 docs/design/01「实现进度（里程碑索引）」）。
- 已确认决策：①**v1 只做兼容模式**（光标裁剪 + 窗口守卫 + 置顶容器）；原计划的 v2 专业模式（Specialized Display + 自定义合成器）**随「只支持一块外屏」决策整体作废**，不再作为路线备选；②副屏内容：纯展示为主 + 过界手势（长按 Alt 解锁、松开裁回）；③技术栈 **.NET 10 + WPF + WebView2**（net10.0-windows；原定 .NET 8 已于 2026-11-10 EOL，经用户确认升级）；④插件 = Web 模块、本地即信任无沙箱；⑤~~宿主应用窗口保留在 v1~~（**2026-12-12 重做为「托管模式」**：按应用「钉」副屏、与接管互斥、不建容器不抢 z 序；见 docs/design/41）；⑥~~视频壁纸~~（**2026-12-12 删除视频与网页壁纸**，壁纸只留图片 / 文件夹轮播，用户要求「更清亮」；当时的选型实测存档在 docs/archive/04-video-decode-pipeline.md）；⑦**只支持一块外屏**（2026-11-18 用户确认：产品形态就是「主屏 + 一块副屏」，**多副屏同时接管不做**）；⑧**插件市场已删除**（2026-12-19 用户确认不再支持：索引仓库 / 市场页 / 来源记录 / 探针全部移除；本地导入、模板、打包工具与 R8 隔离保留，原方案归档见 docs/archive/11-plugin-market.md）
- **改引擎 / 控制器 / 导航 / 设置写入前必读 docs/design/32**（2026-12-04 加固的不变式与回归网）。
- **暂缓项（用户 2026-12-03 决定，别当待办催）**：
  - **README 演示动图** → 等产品观感满意了再录屏（现在不做）；
  - **安装包代码签名** → 等真有除用户以外的使用者时再买证书接入（现在不做，
    安装包保持未签名，README 已写「已保护你的电脑」的绕过说明）。
- 已结案：「智能光标边界退化」疑点——**不是回归**，是 `GetClipCursor` 读数依赖光标位置
  与会话内墨迹（分段 + 动态内缩按设计工作，热点实测可达离接缝 3px）；
  可复现探针 `tools/regression/cursor-boundary-probe.ps1`，见 docs/research/07。
- **下一轮待办（2026-12-19 收工交接，按优先级）**：
  - **已完成并随 v1.30.0 发布（2026-12-19）：默认仪表盘（功能版，用户拍板动第二位）**：
    `Core/Settings/DefaultDashboard`（纯逻辑 + `DefaultDashboardTests` 46 项）：`BuildLayout` 标准（高 ≥1040，L7 结构）/
    紧凑（三列 C 结构）两套像素几何，竖屏 / 过小 / 校验失败回退网格；`Apply`（外观 + 内置插件顺序启用，保留壁纸与第三方）/
    `ApplyFresh`（+ 必应壁纸）/ `CssViewport`（物理 ÷ DPI/96，无副屏回退 1920×1080）；
    `CardAppearance` 默认不透明度 90→76、智能底色默认开；首装在 `App.xaml.cs` 调 `ApplyFresh` 不写盘；
    设置 → 显示「恢复默认仪表盘」经 `SettingsWindow.RestoreDefaultDashboard` 事务化（同一草稿 Capture→Apply→落盘→重建插件页→回填→OnSaved）；
    sysmon 2.1.1（`is-dense` 阈值 300→430、`.sm-lanes` space-between）；
    探针 `--layout-shot`（`Diagnostics/LayoutShotProbe.cs`）保留并登记（布局 / 观感视觉回归用，不可并行）；
    验证：`tools/check.ps1` 全绿（1173 .NET / 211 前端）；探针截图确认 1600×900（Token 372 高无滚动条，340 会出已回写公式+文档+单测）
    与 1920×1080 两套默认布局观感干净；发版走 `release.ps1 -Publish -Yes`（4 附件齐全、Release URL 校验通过），
    delta 1.29.3→1.30.0 **6.38s 基包对上**，正式实例已升级到 v1.30.0 并自动拉起（5 个插件加载正常）。
    **剩余观察**：真机首装路径（无 settings.json 启动）与「恢复默认仪表盘」真机点击流未跑（单测层已覆盖逻辑）；
    1536×864 紧凑档未截图目检（sysmon 428 < 430 收趋势属预期）。
  - **已完成并随 v1.29.3 发布（2026-12-19）：删除插件市场相关功能**：
    删除 `PluginMarketClient/Index/Rules/Service`、`InstalledPluginStore`、`PluginMarketCoordinator`、`MarketProbe`、
    `PluginsPage.Market.cs`、`PluginVersionPickerWindow`、`PluginMarketTests`、`tools/build-market-index.py`；
    接线清理（`App.xaml.cs` / `AppPaths` / `ProbeDispatcher` / `UpdateConfiguration` / `CommandLineOptions` / `SettingsWindow` / `PluginsPage`）；
    设置页行尾恢复「id · vX · 内置」，DetailsExpander 去掉市场句；
    保留本地导入的同 id 升级替换 + 失败回滚（`PluginInstaller` 去掉 `PluginInstallOptions` / `PluginPackageHash`，
    `PluginService` 去掉 `ImportMarketPackage` / `InstalledRecord` / 来源记录）；manifest 删可选 `screenshot` 字段（解析 / 规范 42 / `check-plugins.py` / 测试）；
    `docs/research/11-plugin-market.md` 移入 `docs/archive/` 并加退役头（§六 R8 隔离仍现行，代码注释引用改指归档路径）；
    同步更新 AGENTS / docs/README / archive/README / design 01/02/03/12/42 / research 00/10；
    用户确认删除本地副本 `dist/ScreenMate-Plugins` 与 `../ScreenMate-Plugins`（GitHub 远程仓库待用户自行归档/删除）；
    验证：`tools/check.ps1` 全绿（1149 .NET / 211 前端），`--plugins-probe` exit=0（ready:5 / clock ticks True）、
    `--isolation-probe 3` exit=0 verdict PASS、`settings-pages.ps1` 冒烟通过（7 页 + 插件设置页、无 ERROR）；
    发版走 `release.ps1 -Publish -Yes`（4 附件齐全、Release URL 校验通过），本机增量实测 GitHub feed 超时 30s，
    改用 `--update-now --update-source dist\vp` 本地源验收：delta 1.29.2→1.29.3 **4.41s 基包对上**，
    正式实例已升级到 v1.29.3 并自动拉起（5 个插件加载正常）。
    **剩余观察**：真机设置 → 插件页目检（市场区确实消失、已安装列表 / 启用 / 排序 / 卸载手感）；
    `%APPDATA%\ScreenMate\plugin-market` 缓存目录未删（用户数据，未获删授权，现已不再读写）；
    旧 `installed-plugins.json` 若存在也不再读写；GitHub 远程仓库 `ScreenMate-Plugins` 待用户自行归档/删除。
  - **已完成并随 v1.29.2 发布（2026-12-19）：Token 用量设置页密钥管理重做（只列在用的厂商 + 下拉框添加）**：
    规则下沉 `Plugins/PluginSecretPanelState`（Visible = 已配置 ∪ 本次添加，manifest 顺序；Available = 其余；单密钥插件始终显示、不出下拉框；Add/Dismiss/SetConfigured），12 项单测；
    `App/Settings/SecretListEditor.cs`（从 PluginPage 拆出，PluginPage 回到 295 行，满足 600 行预算）；
    每条密钥一根横条（名称 + 状态 meta + PasswordBox + 显示 + description + 控制台链接 `LinkButtonStyle` + 测试连接 + 清除/移除），
    未配置临时行「移除」不调存储层、已配置「清除」删除成功才收起（失败保留并显示错误）；「添加密钥」下拉框（占位项禁用）选后出现并聚焦输入框；
    manifest `secrets[]` 可选 `description`（1..200 字；42 §2.3 / 解析器 / `check-plugins.py` / token-usage 2.2.0，`label` 缩短）；
    验证：`tools/check.ps1` 全绿（1198 .NET / 211 前端）；真机设置页截图冒烟（默认只显示 MiniMax 横条、下拉框展开、键盘选小米 MiMo 后新增未配置横条且输入框获得焦点、无日志异常）；
    发版走 `release.ps1 -Publish -Yes`（4 附件齐全、Release URL 校验通过）；
    本机增量实测：GitHub feed 时段性超时（github.com 连续超时 30s，重试 5 次未过），改用 `--update-now --update-source dist\vp` 本地源验收，
    delta 1.29.1→1.29.2 **4.45s 基包对上**，正式实例已升级到 v1.29.2 并自动拉起（5 个插件加载正常）。
    **剩余观察**：真机深色主题 / 820 窄窗口下的密钥横条排版目检（描述会换行）；真实输入→保存/清除/测试连接未在真机点击（避免写真实密钥）。
  - **已完成并随 v1.29.1 发布（2026-12-19）：系统监控 v2.1.0 遥测车道 + Token 用量 v2.1.0 配额账本（视觉重做）**：
    只动视觉 / 信息层级 / 文案，数据解析、密钥、桥契约不变；`sysmon` 去环形表 + 嵌套小卡 → 每条指标一条车道
    （色点 + 名称 + 次读数 + 右对齐 28px 读数 → 线性用量条 →（GPU）显存·显卡风扇·功耗纯文本行 → 该指标自己的面积 sparkline），
    无独立显卡只留一行「未检测到显卡」，分档 `is-dense`(h<300) / 容器查询 20em·14em / `is-compact`(w<220) / `is-short`(h<200)；
    `token-usage` 去配速盘 + 厂商卡 → 配额账本（窗口名 + 剩余大数字 + 配速条：实心=已用 / 幽灵段=时间进度 / 白竖线=时间进度 + 上下文行 + 明细行；
    余额型只显示金额与明细不画条；无 reset 不画时间进度也不给节奏判定；分档容器查询 20em·15em / `is-compact`(w<240) / `is-short`(h<190)）；
    测试：frontend 211 项（sysmon 9 / token 14，markup 断言改写、语义断言全保留）；
    新宿主探针 `--plugins-probe`：`ready:5 / frames:5 / errors:[]`、clock ticks True；
    发版走 `release.ps1 -Publish -Yes` 一次通过（4 附件齐全、Release URL 校验通过）；
    本机增量实测首次 GitHub feed 超时重试通过，delta 1.29.0→1.29.1 **4.67s 基包对上**，
    正式实例已升级到 v1.29.1 并自动拉起（5 个插件加载正常，托盘用量 MiniMax 200）。
    **剩余观察**：真副屏目检两张新卡片（亮壁纸 / 低不透明度 / 玻璃模糊下的发丝线与幽灵段对比度、多厂商滚动节奏、
    显卡型号窄车道截断）；真实 Key 仅 MiniMax 线上验证过，其余 6 家与 GLM 非 Bearer 鉴权需真实 Key 复验。
  - **已完成并随 v1.29.0 发布（2026-12-19）：用量 7 家国内厂商 + 配速盘、系统监控环形仪表 + 趋势、天气天光弧 + 简报**：
    `token-usage` v2.0.0（7 家 / 端点组回退 / 规范可选 `authHeader`+`authPrefix`，桥统一按 manifest 注入）；
    `sysmon` v2.0.0（环形仪表 + 30 次 sparkline + ACPI/CPU 标签）；
    `weather` 3.5.0（天光弧用次日预报 `days[1]` 日出、规则简报最多两句）；
    测试：frontend 209 项（weather 46 / token 13 / sysmon 8），C# 契约与设计/插件门禁全过；
    发版走 `release.ps1 -Publish -Yes`（首次 git push 连接失败重试通过；首次本机检查更新 GitHub feed 超时，重试通过）；
    Release 4 附件齐全、URL 校验通过；delta 1.28.0→1.29.0 4.44s 基包对上，正式实例已升级到 v1.29.0 并自动拉起
    （5 个插件加载正常，托盘用量真实请求 MiniMax 200）。
    **剩余观察**：真副屏目检三张新卡片（宽窄卡 / 低不透明 / 亮壁纸）；真实 Key 仅 MiniMax 线上验证过，
    其余 6 家与 GLM 非 Bearer 鉴权需真实 Key 复验。
  - **已完成并随 v1.28.0 发布（2026-12-19）：时钟极简大字样式 + 月历节日、公休日与农历**：
    时钟 `style` 设置 `flip`（默认）/ `minimal`（极简大字；宽容器查询写 `--ck-min-w-*`、高 `onSizeChanged` 写 `--ck-min-h-*`，最终 `min()` 取值，6 个运行时变量登记 `check-design.py`）；
    月历 `showHolidays` / `showLunar` 独立开关（默认都开）：格子两行（农历 + 节日 / 休班，标题与可访问名两者都带），今日区两行（节日说明 + 完整农历）；
    节日数据含公历 / 农历节日（含短腊月除夕）、清明（2000–2099 公式）与 2025–2027 官方放假调休（gov.cn 原文核对，2028+ 回退法定当天）；
    农历改用内嵌 1901–2100 年表（.NET `ChineseLunisolarCalendar` 生成，`tools/gen-lunar-table.ps1 -Verify` 全表 200 项 / 73,028 天 + 基准向量；Node 22.23.2 ICU 78.2 在 2027/2030 差一天）；
    窄卡 `<24em` 顶栏横排（标题数字 title 档、标签行高 12px），`<18em` 有休 / 班只留单字「休」/「班」、纯节日保留 2 字简称、农历文字保留；
    测试：clock 13 项 + calendar 16 项（含双开农历可见、2025–2027 休 / 班逐日全量对照）；
    发版走 `release.ps1 -Publish` 一次通过（4 附件齐全，Release URL 校验通过）；
    delta 1.27.1→1.28.0 5.48s 基包对上，正式实例已升级到 v1.28.0 并自动拉起（5 个插件加载正常）。
    **剩余观察**：真副屏目检（极简时钟字号 / 低不透明度可读性；月历默认 2×2 三行内容密度、360 顶栏信息量、240 单字休 / 班清晰度）；
    2028 年及以后需补 `HOLIDAY_SCHEDULES` 年度安排。
  - **已完成并随 v1.27.1 发布（2026-12-19）：开关插件后卡片变空白 + 重新启用的插件不显示（两个前端 bug 修复）**：
    ① 清单同步不再移动 iframe 节点（移动 = iframe 重新加载；重排把就绪卡片全重挂 → 整屏卡片空白、只能重启）→
    卡片顺序改用 CSS `order`（`plugin-host.js` `syncOnce`）；
    ② 自由布局自动补位先按 layout 落位再量矩形、壁纸层不算避让障碍（顺序反了 + 壁纸铺满整屏 = 处处重叠 →
    新卡片叠到左上角被盖住，直到「重置为网格」）；（`dashboard.js` `applyLayout` / `ensureFreeLayoutEntries`）；
    两条前端回归测试（`tests/frontend/dashboard-edit-plugins.test.mjs` 各补 1 条，已验证去掉修复会红）；
    真 WebView2 探针复现并验证修复；发版走 `release.ps1 -Publish`（push 首次连接重置，重试通过），
    delta 1.27.0→1.27.1 4.68s 基包对上，正式实例已升级到 v1.27.1 并自动拉起。
    **剩余观察**：真副屏目检（设置里开关中间位置的插件后其它卡片不受影响、重启后重新启用的插件落在空位上）。
  - **已完成并随 v1.27.0 发布（2026-12-19）：时钟 / 月历插件 v2 拟物重做 + 删除台灯与倒数日**：
    时钟 v2.0.0（机械翻页钟：4 片翻页页片 + 中缝铰链 + 透视翻页动画 + 冒号黄铜圆点 + 日期星期 + 凹槽秒窗 + 12h 上午/下午徽标；
    9 色板 `theme.providers` → JS 注入 `--ck-*`；容器查询 4 档 + `onSizeChanged` 矮卡紧凑态；reduced-motion 跳过翻页并即时落定；
    12h 午夜 12 点；500ms 托管定时 + 450ms 翻页收尾兜底；`tests/frontend/clock-plugin.test.mjs` 10 项）；
    月历 v2.0.0（暖白纸质月历页 + 金属装订孔 + 叠页底边；宽卡左大号今日 / 右整月网格、窄卡顶部今日条；
    按当月周数 5/6 行动态网格 + 相邻月灰字补位；今日强调圆点 + 加粗 + `aria-current="date"`；周起始日设置 日/一；30s 轮询仅日期变才重排；
    `tests/frontend/calendar-plugin.test.mjs` 9 项）；删除 `plugins/lamp` / `plugins/countdown` 并清理引用（保留 `ctx.light` 能力与两个退役保留 id）；
    登记 `check-design.py` 运行时变量；发版走 `release.ps1 -Publish`（preflight 首次 GitHub 连接失败，重试通过），
    delta 1.26.0→1.27.0 4.50s 基包对上，正式实例已升级到 v1.27.0 并自动拉起。
    **剩余观察**：真副屏目检（翻页动画观感与分钟边界、纸质月历纸面 / 装订孔在真实 WebView2 下的观感、极窄卡 / 0% 不透明 / 高对比度表现；
    真实用户设置里仍含 `countdown` / `lamp` 的 PluginOrder / DisabledPlugins → 加载 4 卡无幽灵卡片无报错已验证，保存/编辑器闭环可再目检）。
  - **已完成并随 v1.26.0 发布（2026-12-18）：天气插件 v8——图表/7 天/图标/其他地点/动画重做**：
    24h 刻度文字移进图内（基线之上、相邻刻度中点画低对比度竖向虚线）、日出日落按真实分钟映射到 x 轴（降水柱带短竖线 + 图顶标签，旧缓存缺 `hours[].time` 回退 `now.time` 整点）；
    7 天改左右式（左：星期/图标/降水概率，右：全周公共温标竖条 + 高低温数字；≤46em 改 4+3 两行）；
    指标图标（风向袋按蒲福风级展开并指向风吹去方向 / 空气 6 档口罩 / 湿度水滴填充 / UV / 能见度 / 气压，行内图标 24px）；
    其他地点竖向单列、同屏最多 2 行、每 8 拍轮换（末页占位行保持高度）、删掉点击切换与旧 active 状态（当前地点 = 列表第一项）；
    天空与粒子各拆 a/b 双层交叉淡入淡出（旧层淡出 0.8s 后 visibility:hidden + 子动画暂停）；manifest 3.3.1→3.4.0；
    回归网 `weather-plugin.test.mjs` 38 项；发版走 `release.ps1 -Publish`（push 首次网络不通，重试通过），
    delta 1.25.0→1.26.0 3.4s 基包对上，正式实例已升级到 v1.26.0 并自动拉起。
    **剩余观察**：真副屏目检（竖放卡 4+3 的 7 天排布、24px 风兜/口罩图标可读性、24h 图内标签与曲线/日出日落标签是否相撞、其他地点 8 秒轮换节奏）。
  - **已完成并随 v1.25.0 发布（2026-12-18）：智能卡片底色 + 不透明度下限 0% + 文字适配**：
    设置 → 外观 → 副屏仪表盘新增「智能卡片底色」（默认关）；前端纯模块 `js/card-tint.js` 按 cover 裁剪采样壁纸 64px，
    提取主 / 次色并派生亮度不超过默认玻璃 75% 的两色轻渐变（`--card-tint` / `--glass-fill`），文字 / 描边 / 高光 /
    语义色按实际合成背景选浅 / 深极性并保证 ≥4.5:1；关闭智能底色时前景保护仍在（默认 token 不达标就适配）；
    不透明度 <70% 自动加文字阴影；亮底深字极性把 `--surface-overlay` 换浅、天气 `--wx-scene-opacity` 降到 0.35；
    变量写 `#grid` 不污染工具条并经 `setThemeVars` 中继进 iframe（SDK 取消变量 `removeProperty`）；
    `WallpaperResourceServer` 补 `Access-Control-Allow-Origin: https://screenmate.local`（canvas 读像素 / 预烤模糊）。
    不透明度滑块 Minimum=0；相关文档 40 §2.5 / 45。发版走 `release.ps1 -Publish` 全流程，delta 1.24.0→1.25.0 4.46s 基包对上；
    正式实例已升级到 v1.25.0 并自动拉起。
    **剩余观察**：真副屏目检（智能底色在不同壁纸下的观感、0% 透明 + 彩色壁纸的文字清晰度、设置页开关真机手感）；
    低不透明度 + 复杂壁纸只靠平均色 + 阴影兜底，无法逐像素保证；天气插件以外的插件若有自绘深色场景，亮底深字下需自行适配。
  - **已完成并随 v1.24.0 发布（2026-12-18）：网络壁纸 v2——国内来源 + 黑屏根因修复 + 手动刷新**：
    来源 = 必应每日一图（`cn.bing.com` UHD 4K，回退 1920）+ 小鸟壁纸 风景 / 小清新 / 萌宠（4K 原图，https 图片 CDN，
    主机白名单 + 关键词过滤）；旧 Picsum / NASA 枚举保留读取并归一化。修复 = `WallpaperResourceServer` 经
    `WebResourceRequested` 动态供图（不再依赖虚拟目录映射；`PluginFrameHost` 放过非插件主机）、
    `ImageFileValidator` 魔数+文件尾+尺寸校验、失败保留旧缓存与兜底来源、`WallpaperHost.Apply` 不再清 `_rotating`、
    启动先上缓存再后台刷新、失败 15/30/60 分钟退避。设置页新增状态行 + 「立即刷新」。
    回归网：`NetworkWallpaperSourcesTests` / `NetworkWallpaperCacheTests` / `WallpaperPathResolverTests`（1165 项全过）；
    设置页冒烟通过；`--dev-preview` 截图确认壁纸真实显示。
    发版走 `release.ps1 -Publish` 全流程；delta 增量实测通过（1.23.5→1.24.0，3.7s，基包对上）；
    正式实例已升级到 v1.24.0 并自动拉起，启动日志显示网络壁纸已刷新并切换。
    **剩余观察**：真副屏目检小鸟壁纸三个分类的实际观感 / 手动切换来源与「立即刷新」按钮的真机手感
    （当前用户设置仍是必应每日一图）。
  - **已完成并随 v1.23.5 发布（2026-12-18）：天气插件 v7.1——「其他地点」改紧凑文字 + 天气图标行**：
    按真机目检反馈去掉卡片块，改为单行文字行（图标 + 名称 + 现象 + 温度 + 高低温），仍在当前地点下方；
    manifest 3.3.1，43 §十四；发版走 `release.ps1 -Publish` 全流程，delta 增量实测通过
    （1.23.4→1.23.5，4.8s，基包对上；GitHub feed 两次超时后第三次通过）；正式实例已升级到 v1.23.5 并自动拉起。
    **剩余观察**：真副屏目检紧凑行的排版（宽/窄卡）、切换手感，以及设置页地点编辑器真机目检
    （添加/搜索候选/移除/上限/主题观感）。
  - **已完成并随 v1.23.4 发布（2026-12-18）：天气插件 v7——设置里的地点列表编辑器 + 卡片「其他地点」块**：
    `places` 设置类型（manifest 规范 42 §2.2、解析/归一化 `PluginManifest`、条目模型 `PluginPlaceList`、
    宿主候选搜索 `Core/Places/PlaceSearch` 走 NetProxy、WPF `PlaceListEditor` 只做胶水）；
    天气插件 manifest 3.3.0，`locations` 升 places（旧逗号字符串兼容读取、保存升级为数组；内置插件随宿主升级，回滚旧版不识别数组）；顶栏只留当前地点，
    多地点时 `.wx-places` 块集中展示其他地点（紧凑文字 + 天气图标行：图标/名称/现象/温度/高低温，点击切换，最晚才降级）。
    回归网：`PluginPlaceListTests` / `PluginPlacesManifestTests` / `PlaceSearchTests` + 天气前端单测 + 门禁全过。
    发版走 `release.ps1 -Publish` 全流程，delta 增量实测通过（1.23.3→1.23.4，4.6s，基包对上）；
    正式实例已升级到 v1.23.4 并自动拉起。
    **剩余观察**：设置 → 插件 → 天气页真机目检（添加/搜索候选/移除/上限/主题观感）与真副屏目检「其他地点」块
    （排版、窄卡单列、点击切换手感）。
  - **已完成并随 v1.23.3 发布（2026-12-18）：天气卡片拖拽后数据块永久消失修复**：
    根因 = `syncLayout` 升档条件要求「单次高度增量 > 40px」，逐帧拖拽永远不成立 → 降档一次锁死；
    修法 = 升档判据改为 `requiredHeight(prev) <= bodyH + FIT_TOLERANCE`（与降档同容差）；
    回归网 `weather-plugin.test.mjs` +3（逐帧拖小拖回 / 每次+2px 逐档升回 / 重启大卡片完整布局）。
    发版走 `release.ps1 -Publish` 全流程（tag push 首次网络重置，手工重试推送成功后建 Release + 校验）；
    delta 增量实测通过（1.23.2→1.23.3，3.7s，基包对上）；正式实例已升级到 v1.23.3 并经截图目检
    天气卡片 487×877 恢复完整信息（24h / 7天 / 风·空气 / 指标行全部显示）。
    **剩余观察**：真副屏拖拽手感目检（拖小逐档收块 / 拖大逐档回）。
  - **已完成并随 v1.23.2 发布（2026-12-18）：天气卡片 v6 风感联动 + 风/空气独立行**：
    风向/风速驱动雨丝斜向与雨速、雪摆幅方向/幅度、云/雾漂移方向与节奏（风况刷新原地更新 CSS 变量/雨丝瓦片，
    保留动画相位）；新增 `.wx-atmos` 行（风：方向箭头+等级+km/h+阵风；空气：色点+AQI 等级+PM2.5/PM10/O₃），
    原指标行只留湿度/能见度/UV/气压；块降级变体新增 `atmos`（先收指标、再收风/空气）；窄卡按容器查询收起次要读数；
    天气 manifest 3.2.0。发版走 `release.ps1 -Publish` 全流程（网络重置断了 git push，手工重试推送 main/tag 后
    继续建 Release），delta 增量实测通过（1.23.1→1.23.2，4.2s，基包对上）；正式实例已升级到 v1.23.2。
    **剩余观察**：真副屏目检风感动画观感（雨丝倾角/云雨速度/雪摆幅）与风/空气行在真实天气数据下的排版。
  - **已完成并随 v1.23.1 发布（2026-12-18）：天气卡片 v5 反馈修正**：
    场景固定像素瓦片（雨/雪/星）+ 等比 SVG 云（不再随卡片拉伸）、四边嵌套遮罩羽化、补 `.wx-scrim`、
    24h 曲线两行刻度（时间 + 温度）+ 图例 + 当前点标注、7 天「低—温区条—高」全周公共温标 + 冷/暖分色、
    地点字号放大、华氏极值二次换算修复；插件设置新增 `description` / `optionLabels`（42 §2.2），
    天气 manifest 3.1.0 接入。发版走 `release.ps1 -Publish` 全流程，delta 增量实测通过
    （1.23.0→1.23.1，4.5s，基包对上）；正式实例已自动拉起 v1.23.1 并加载天气插件。
    **剩余观察**：真副屏目检 v5 观感（云/雨羽化/7 天条），设置 → 插件 → 天气页的说明文案与下拉中文名目检
    （发版时正式实例在跑，未跑设置页 UIA 冒烟）。
  - **已完成并随 v1.23.0 发布（2026-12-17 下午）：副屏编辑模式可增删插件卡片**：
    卡片右上角叉号 = 取消启用该插件（不卸载）；工具条「添加插件」面板 = 启用已安装但未启用的插件。
    实现：页面新增 `.sm-card-remove` / `.sm-add-plugin-popover`；宿主新增桥方法 `plugins.listAvailable` /
    `plugins.setEnabled`（仅宿主页面可调）；`PluginService.SetEnabled` 成为启停插件的唯一入口（走 `SettingsMutator`）；
    设置窗口开着时同步刷新插件启用开关。
    回归网：`tests/frontend/dashboard-edit-plugins.test.mjs`（真实 dashboard.js + plugin-host.js 的假 DOM 跑通两条链路）
    + `PluginServiceTests` / `BridgeCallerTests` / `layout-engine.test.mjs`（placeNewCard）。
    发版走 `release.ps1 -Publish` 全流程，delta 增量实测通过（1.22.3→1.23.0，5.4s，基包对上）；
    真副屏目检通过（叉号位置 / 面板观感 / 新卡片落位）。
    **剩余观察**：插件 iframe 越权调管理桥的路径只能在单测层覆盖（CDP 列表不暴露 iframe target）。
  - **收工状态（2026-12-17 午）**：天气卡片拖拽「下方大空白 / 内容提前缩小」+「内容和底板一条分界线」
    已修并随 **v1.22.3** 发布（root cause 与修法见 43 §八：frame 填充链 + 变体阶梯按栈高选 + 场景溶入玻璃；
    含两处跨插件变更：所有插件自由布局内容铺满、缩放下限 = manifest minSize 说了算）。
    发版走 `release.ps1 -Publish` 全流程，delta 增量实测通过（1.22.2→1.22.3，4.3s，基包对上）；
    正式实例已拉回，跑 v1.22.3。
    **剩余观察**：① 真机目检拖拽手感与「场景溶入玻璃」观感（无头 harness 已验，真副屏没摸过）；
    ② 可选审美变体「天窗更大、天空更透」（现天区约占上部 1/3，拉长场景遮罩实心段即可）；
    ③ 拖拽复现 harness 与评审截图已清理（2026-12-17 收工，用户点头）；
       要重建照 43 §八 的打法（真实链路拖拽 harness：真 dashboard.js + plugin-host.js + 真 SDK + 真插件 + 合成指针事件）。
  - ~~2026-12-17 晨：天气插件 v2 → 视觉评审 → v3 设计语言~~ **已随 v1.22.0/1.22.1/1.22.2 发布**：
    **收工状态（2026-12-17 晨）**：三连发均走 delta 增量实测通过；CI 绿、
    真机数据链路已验：IP 定位 + open-meteo / 空气质量双 200。
    剩余观察（已并入上方）：v3 观感目检、可选审美变体；评审产物已清理。
  - ~~天气插件 v2 + 视觉迭代~~ **v2 随 v1.22.0、评审修正随 v1.22.1、v3 设计语言随 v1.22.2 发布**：
    信息面 / 多地点 / 场景动画 / 响应式全落地；评审轮（16 项）与 v3 重做（去 emoji / 数据成形 / 排版化，
    六轮目检）见 docs/design/43 §六/§七。
    门禁 + check.ps1 + 渲染回归测试（`tests/frontend/weather-plugin.test.mjs`）+ `--plugins-probe` +
    无头截图四档宽度目检全过（详见 docs/design/43 §五）；发版走 delta 增量实测通过（1.21.3→1.22.0，4.6s）。
    **剩余观察**：真机目检动画观感（正式实例已在跑新插件；真实数据链路已验通：IP 定位成都 + open-meteo 200）。
  - ~~2026-12-16 晚二：开机静默启动 + 启动时任务栏图标闪烁~~ **已完成并随 v1.21.3 发布**：
    闪烁根因 = 三个隐藏 `HwndSource` 消息窗口「先建普通窗口、事后补 `WS_EX_TOOLWINDOW`」（默认 `WindowStyle`
    含 `WS_VISIBLE`，建出来瞬间任务栏给按钮）→ 现在创建时就带 `ExtendedWindowStyle`（约束见上文）；
    静默启动 = 自启项自带 `--silent`（旧值 `StartupService.EnsureSilentFlag` 幂等迁移），欢迎窗与顺利类
    状态气泡不弹（气泡出口 `App/Tray/TrayNotifier`：`Status` 静默可吞 / `Always` 问题照弹）。
    增量实测 1.21.2→1.21.3 走 delta（5.3s）；真机已验：Run 值已迁移、正式实例跑 v1.21.3、CI 绿；
    期间坑⑧（GitHub 晚高峰 API 波动 1.5~23s 顶破 30s 检查超时）重试即过，未改代码。
    **剩余观察**：下次开机目检（不闪窗口 / 不弹状态气泡）。
  - ~~2026-12-16 晚：插件「时钟不走 / 无法联网」排查修复~~ **已完成并连发 v1.21.1 + v1.21.2**：
    ① 本地代理联网被 SSRF 内网拦截误杀（`Core/Net/ProxyEndpoints` 代理跳板豁免 + 真 socket 行为测试）；
    ② 托管定时器暂停/恢复双通道死掉（iframe 内 `syncPaused` 单通道，v1.19.1 R8 引入）；
    ③ **时钟停在首帧的真凶** = 定时器回调 `this` 没绑注册对象（v1.19.0 插件迁移引入；42 §4.2 已补契约，
    内置插件 + 模板 `.bind(this)` 双保险）；④ 旧市场探针曾把假 clock 桩写进随包 `web\plugins\`（已隔离到临时目录）。
    回归网补盲区：SDK 契约测试（回调 `this` = 注册对象）+ `--plugins-probe` 增「clock ticks」两帧比对判据；
    三处修复都做过敏感性验证（去掉修复 → 测试变红）。收工状态（2026-12-16 晚）：工作区干净、CI 绿、
    正式实例跑 v1.21.2；剩余观察项：用户日常目检时钟 / 倒数日。
  - ~~2026-12-16 插件规范 v1 + 工程化 + 内置插件迁移~~ **已完成并发布 v1.19.0**：规范 [docs/design/42](docs/design/42-plugin-standard.md)、
    解析强校验/密钥前缀白名单修复/`ctx.storage`/`ctx.appearance`/状态补发/安装器禁可执行文件/`tools/check-plugins.py`
    （接入 check.ps1 与 package-plugin.ps1）、7 个内置插件 + 模板迁移；增量实测 1.18.2→1.19.0 通过（delta 3.9s）；
    开发版号 `1.19.1-dev` 已推送，git 工作区干净（2026-12-16 收工）。
  - ~~2026-12-16 布局编辑器两个缩放 bug~~ **已修并随 v1.18.1 发布**：① 缩放只能拖大、拖不回去
    （内容高度下限改为临时 `height: auto` 量自然高度）；② 两张卡重叠时下层缩放手柄画到上层卡上
    （`.plugin` 加 `isolation: isolate`）；记录见 docs/design/23 与 40。
  1. ~~100 卡规模化改造~~ **已完成并发布 v1.18.0（2026-12-15）**：单次模糊 / Shadow DOM + blob 脚本隔离 /
     SDK v2 批量桥 / 托管定时器 / 增量生命周期 / 性能档位 + 看门狗 / 光效层 + 台灯插件 / 自适应网格
     （autoColumns 上限 16、紧凑卡片隐藏头、manifest `minSize`、clock/weather/sysmon 自适应）/
     暂停状态机（可见性 + 休眠/锁屏/电池）/ `--perf-probe` + 进程树内存度量；4K 等效面积实测 100 卡
     p95 13.1ms、JS 堆 2MB。发版增量实测通过（1.17.1→1.18.0 delta 5.94s）；CI/门禁全绿；
     开发版号 `1.18.3-dev` 已推送，git 工作区干净。
  2. **可选后续（都不阻塞）**：
     - 真 4K 显示器目检 / 真副屏接管回归（`tools\regression\real-screen-regression.ps1`）；
       没有 4K 屏时用 `tools\perf-probe.ps1` 测 4K 等效面积（`--size` 是物理像素）。
     - 全屏应用盖住副屏时的「遮挡暂停」检测（当时评估易误报，未做）。
     - 可选性能优化（当前不是瓶颈）：`system.stats` 宿主推送代替每卡轮询、桥处理移出 UI 线程。
     - 组合根下一批拆分（docs/design/32 §六）仍为可选（R8 隔离已做，见 docs/archive/11-plugin-market.md §6.2）。
  3. **旧一轮备忘记事（2026-12-13，均已了结）**：组合根拆分 / PR #5 / 托盘图标目检 / 覆盖补测 /
     CI `--gdi-probe` 全过上收；其余 dependabot 分支（checkout-7 / setup-dotnet-6 / NuGet 五支）未动，下次盘点。

  1. ~~组合根拆到 1200~~ **已完成（2026-12-13 同日晚）**：启动编排 → `SingleInstanceCoordinator`、
     命令行自更新 → `UpdateCommandRunner`（+ `VelopackUpdateService.FromOptions`）、
     开发模式 → `DevModeCoordinator`，`BuildApplication` 尾部抽成 `RunStartupSequence`，
     `DpiAt`（纯逻辑）下沉 Core `DisplayDpiLookup`（带单测）、环境错误弹窗抽成 `Windows/EnvironmentErrorDialog`；
     组合根 1427 → 1184 行，**门禁预算已降到 1200**（check.ps1 / 本文档 / docs/design/32 同步改）。
     启动链路冒烟全过：主实例启动+自动接管 / 二次实例交接两侧 / `--update-now` 退出红线 / `--dev-sim` /
     设置窗口逐页（`tools/smoke/settings-pages.ps1`）。下一批拆分候选见 docs/design/32 §六
     （BuildApplication 主体的插件栈 / 接管引擎 / 托盘装配 —— 要搬字段所有权，风险高，单独一轮）；
  2. ~~托盘图标真实托盘目检~~ **已过（2026-12-13 用户真机目检）**：两态辨识、边缘锐利度、
     点击热区居中、溢出区弹层、浅色任务栏都没问题 —— **待办清单已清零**。
     下一轮起点自选：docs/design/32 §六 的组合根下一批拆分候选（插件栈 / 接管引擎 / 托盘装配，风险高），
     或 docs/research/09 的 `PluginManifest` 负路径补测（不急）。
  已完成（2026-12-13 同日）：**补测**（原 #3）—— CursorClipDepth / WindowGuardRunner / IPeriodicTimer 拉到 100%，
  NetProxy 到 70.5%（残余是真实网络连接路径），现状与剩余项见 [docs/research/09](docs/research/09-coverage-baseline.md)；
  **CI `--gdi-probe` 首跑观察**（原 #2）—— 挖出并修掉 4 个叠加 bug（ci.yml 内联中文炸 PowerShell 解析 /
  「菜单重建」「光标换图」段在无 shell 会话硬崩 / 包装脚本裸 & 调 GUI 程序不等待致永远红），
  **CI 已全绿且保留该步骤**（“不稳就撤”不成立，红的是脚本不是门禁）。
  杂项备忘（已了结 2026-12-13 同日晚）：**Dependabot PR #5（actions/upload-artifact 4→7）已合并**
  （rebase 到新 main 后 CI 绿才合的；顺手清掉了「挂在旧 ci.yml 上不绿」的遗留）。
  其余 dependabot 分支（checkout-7 / setup-dotnet-6 / NuGet 五支）**未动**，下次盘点；
  收工状态（2026-12-13）：组合根拆分 + PR #5 + 托盘目检均已了结并推送，git 工作区干净，CI 绿。
  已结案（别再当 bug 报）：副屏卡片偏小（用户 2026-12-10 手动调过，正常）；
  `--dev-preview` 预览窗「单屏环境下创建后被隐藏」（多屏环境实测可见，是环境问题）。
- **不做：winget 分发**（2026-11-28 用户决定）：新包入库要 winget-pkgs 维护者人工 approve，
  我们控制不了节奏，维护成本不划算 → 已关掉两个 PR（#491687 / #491790），清单与提交脚本已删除。
  分发只留两条路：**GitHub Releases 安装包** + **应用内检查更新**（Velopack 差分包）
- **插件隔离（R8，已落地 2026-12-16，docs/archive/11-plugin-market.md §6.2）**：每插件跑在自己的 iframe（独立源
    `https://p-<label>-<hash>.screenmate.local`，宿主 `PluginFrameHost` 用 `WebResourceRequested`
    提供文件 + 生成带 CSP 的 frame.html）；**桥身份 = 消息来源 `e.Source` 的 host 反查 pluginId**
    （`BridgeCaller.ForPlugin` 覆盖插件自报的 pluginId；插件不能调 `layout.*`）；
    宿主页面（`screenmate.local`）的桥调用只允许白名单（布局类 + `log`，`BridgeCaller.ForHostPage`）。
    密钥侧维持原边界（宿主代持 + DPAPI + URL 前缀白名单 + 频率上限；`net.fetchSecret` 仅内置插件）。
- **不做**：多副屏同时接管（产品边界：只做一块外屏）
- **发布边界**：所有正式版本均公开发布（公开仓库 + GitHub Release，https://github.com/maikurakiandme/ScreenMate ）。
  **发版授权（2026-12-03 用户确认）**：
  - **补丁版**（只动第三位，如 1.17.1 → 1.17.2）→ 自测 + 增量升级实测通过后**可直接发**，不必再问；
  - **动第二位（功能版，如 v1.10.0）** → **必须先问用户**；
  - 无论哪种，发版流程不变（见 docs/design/30：写说明 → 推 tag → 打包 → 建 Release → 本机增量实测）
  - **版本号规则（2026-11-28 用户确认）**：修 bug 这一类**只加第三位**（补丁号，如 1.3.0 → 1.3.1），
    **不加第二位**（次版本号），避免版本号膨胀；只有明确的大功能才动第二位，且要用户点头。
  - **开发版版本号带 `-dev` 后缀**（2026-12-03）：csproj 的 `<Version>` 写**下一个正式号 + `-dev`**
    （如 `1.9.2-dev`）→ 「关于」页和日志能一眼分清「自己编的」和「装着的正式版」。
    发版时由 `tools/pack.ps1 -Version <正式号>` 覆盖（**不改 csproj 的 `-dev`**）；发完再把 csproj 推进到下一个。
  - 发版流程已工具化：`tools/release.ps1` 一条命令跑完（preflight → check → pack → tag → **push（交互确认）**
    → 建 Release → `--verify` 校验能按 tag 访问）；底层是 `tools/pack.ps1` + `tools/publish_github_release.py`
    （凭据取自 git credential manager，不落盘）。**发版仍需你点头**（push 与建 Release 命中红线），
    脚本不会自作主张；想只看产物用 `-PackOnly`。
  - **不要用已发布过的版本号重跑 `tools/pack.ps1`**：重打会覆盖 `dist\vp` 里该版本的历史 nupkg，
    后续 delta 的**基包**就与用户机器上装的那份对不上 → 用户升级时 Velopack 放弃增量包、
    退回下载 75MB 全量包（真机踩过：2026-11-29）。
    `pack.ps1` / `release.ps1` 现在用 **`docs/releases/published-hashes.json`（入库）** 比对并直接报错；
    **验证打包链路请用新版本号，或 `-SkipSmoke`**。
  - **发版说明与哈希表必须入库**：说明写在 `docs/releases/release-notes-<版本>.md`，
    哈希表是 `docs/releases/published-hashes.json`。两者原先都在 gitignored 的 `dist/` 里
    （2026-12-04 才发现 7 个版本的说明只存在于 `dist/`）——**别再把发版产物当仓库外的东西**。
    **发版说明默认自动嵌进更新包**（2026-12-12）：`pack.ps1` 不传 `-ReleaseNotes` 时自动取
    `docs/releases/release-notes-<版本>.md` → 客户端「关于 → 更新说明」能显示「新版本改了什么」；
    `CHANGELOG.md` 随包（csproj Content）→「关于」页只显示**最新一次**的说明
    （`ReleaseNotesFormatter.LatestSection`，不倒整个历史）。
    **发版说明与 CHANGELOG 条目是对外正式文本，发布前必审**（2026-12-12 用户要求）：
    GitHub Release 与应用内「更新说明」就是用户直接看到的文案，五条标准 ——
    ① 面向使用者说「你得到了什么」；② 不甩内部术语（单测 / 门禁 / check.ps1 / 实测…）；
    ③ 不留过程注记（「用户要求」「用户实测」）；④ 不引仓库内部文件名 / 路径 / 文档编号；
    ⑤ 每条先说变化再说影响，分组用「新增 / 修复 / 调整」。
    内部技术细节只进 git 提交信息与 docs/；标准全文见 docs/releases/README.md「文本标准」。
- 新增依赖须先问（已授权清单见 docs/design/01「计划依赖」）
- 关键实现约束（详见 docs/design/01「实现约束」）：
  - **进程必须 Per-Monitor V2 DPI 感知**（`src/ScreenMate.App/app.manifest`），屏幕坐标一律用物理像素
  - **WebView2 的 CoreWebView2 只能在 UI 线程使用**，后台线程推事件必须切回 UI 线程
  - **插件脚本必须 IIFE 包裹**（顶层 `let/const` 重名会让后加载的插件静默失败）
  - **插件密钥一律由宿主代持**：Key 不进插件 JS、不进 `plugin-settings`（明文 JSON）、不进日志；
    插件通过 `net.fetchSecret` 让宿主带密钥发请求（仅内置插件 + manifest 域名白名单 + 必须 https）；
    落盘用 DPAPI(CurrentUser)（`Core/Secrets/SecretProtector.cs`，P/Invoke crypt32.dll）。
    **内置插件 id 是保留 id**：用户插件不得同名覆盖（否则能顶掉内置插件的密钥声明）
  - **插件隔离与桥身份（R8，2026-12-16 落地，docs/research/11 §6.2）**：
    每插件一个独立源 iframe，宿主 `App/Hosting/PluginFrameHost.cs`：
    - 主机名 `p-<label>-<hash8>.screenmate.local`（`Plugins/PluginHostNames.cs`，纯逻辑有单测）；
      插件目录**不映射虚拟主机**（目录映射的虚拟主机不触发 `WebResourceRequested`）——全部请求由宿主返回
      （frame.html 宿主生成 + CSP 响应头；sdk.js / tokens.css 取随包 web；其余按插件目录读 + 越界拒绝）；
      iframe 导航守卫只许停在它自己的 `/__sm/frame.html`；
    - 插件消息经 `CoreWebView2Frame.WebMessageReceived`，**身份只认 `e.Source` 的 host 反查出的 pluginId**
      （插件的 payload pluginId 一律被 `BridgeCaller.ForPlugin` 覆盖）；插件不能调 `layout.*`；
    - 宿主页面（顶层 `screenmate.local`）的桥调用只允许 `BridgeCaller.HostPageMethods`（布局类 + `log`）；
    - iframe 内 SDK = `src/frontend/js/plugin-frame-sdk.js`（宿主在 `/__sm/sdk.js` 提供；对外 `ctx` 契约不变，
      托管定时器 / 动画预算 / 内容自然高度上报都在 SDK 里）；页面 `plugin-host.js` 只建卡片 + iframe + 转发状态；
    - 密钥侧维持原边界：`net.fetchSecret` 仅内置插件 + `urlPrefixes` 白名单 + 频率上限（30 次 / 10 分钟）；
      `net.fetch` 必须走 `NetProxy`（禁内网、重定向逐跳校验）。
  - **`net.fetch` 的网络边界由宿主强制**（`Core/Net/NetProxy.cs`）：
    仅 http/https、禁内网地址（**含 DNS 解析后的 IP**）、禁自动重定向（宿主手动跟随，≤3 跳，每跳重新校验）、
    超时 ≤30s、响应 ≤2MB；
    **内网拦截不拦「代理跳板端点」**（`Core/Net/ProxyEndpoints.cs`）：走系统代理时代理连接的目标是代理本身
    （本机代理 = 127.0.0.1:端口），当内网目标拒绝会让走本地代理的机器上网全灭（2026-12-16 真机踩过）；
    内网边界退到「URL 主机名判定 + 代理自身策略」，识别不出来的端点仍严格拒绝
  - **系统状态采样不进 UI 线程、缺数据不写 0**（docs/design/33）：
    数据桥 `system.stats` 返回**上一轮**的快照（采样在后台线程，见 `App/Monitoring/`）；
    快源（DXGI / PDH / Win32）每次采，慢源（nvidia-smi / WMI）**5 秒节流**；
    风扇 / GPU 温度等拿不到的项一律 **null**（0 与「没测到」是两回事，不能写 0）；
    **整项缺失的指标直接隐藏那一段**（风扇：设备不暴露 → 系统段的风扇行不显示，GPU 读不到风扇 → 该段不出现），
    单个数值缺失才显示「—」；
    **温度必须带来源标签**：笔记本的 ACPI 热区是**机身温度**（标 `ACPI`），桌面主板传感器才是真 CPU 温度（标 `CPU`）；
    GPU 的占用率/显存靠 **LUID** 与 DXGI 枚举对上（计数器实例名里没有显卡名）。
    真机验证用 `ScreenMate.App.exe --sys-stats-probe`（单实例互斥体之前分流，打两轮原始快照）
  - **诊断能力不进用户默认路径**：页面自检、数据桥自检、DevTools
    只在 `--diagnostics`（或环境变量 `SCREENMATE_DIAGNOSTICS=1`）下开启。
    **因此：打包自检与真机回归脚本启动应用时必须带 `--diagnostics`**（它们的断言依赖自检输出）
  - **诊断探针只许写临时目录**：内置插件 / 前端等随包目录（`web\`）是真实运行时文件，
    探针往里写桩会覆盖真插件（旧市场探针曾把假 clock 写进 `web\plugins\clock\`，
    真插件入口被顶掉 → 时钟卡空白，2026-12-16）；探针自己的假数据一律放
    `Path.GetTempPath()` 下的专属目录，用完删
  - **WPF 对象只能在 UI 线程访问**：启动类 / 后台类任务一律走 `App.RunInBackground`
    （内部是 `Dispatcher.InvokeAsync`，**不能用 `Task.Run`**）；
    跨线程异常会直接变成「某个功能默默不生效」（真机事故：2026-11-29 冒烟）
  - **设置/密钥写入要串行化**：`SettingsStore` / `SecretStore` 内部加锁
    （UI 线程保存与后台定时器落盘可能同时写同一个 .tmp）
  - **布局编辑器的吸附/对齐/撤销算法在前端纯函数模块**（`src/frontend/js/layout-engine.js`，有 `node --test` 单测），
    `dashboard.js` 只做 DOM 胶水——算法改动必须带单测，胶水改动跑 `--dev-sim --edit-layout` 冒烟（docs/design/23）。
    注意两条语义：**网格线吸附跟随网格显隐**（网格隐藏 = 不吸网格线）；**等距吸附的判定标准是修正量 ≤ 阈值**
    （= 离吸附目标的距离，与线吸附同一标准），不是「两段间距差 ≤ 阈值」。
  - **编辑模式可增删插件卡片**（2026-12-17，docs/design/23 §4.8）：
    卡片右上角叉号 = **禁用该插件**（不是卸载），工具条「添加插件」= **启用已安装但未启用的插件**。
    两条硬规矩：
    ① **桥方法 `plugins.listAvailable` / `plugins.setEnabled` 只给宿主页面**（进 `BridgeCaller.HostPageMethods`
       且同时进 `HostOnlyMethods` → 插件 iframe 一律拒绝；`BridgeCallerTests` 盯着这条）；
    ② **启停插件只走 `PluginService.SetEnabled`**（Plugins 层，有单测）→ 经 `SettingsMutator` 落盘 →
       刷新清单与仪表盘；**不许**在页面/桥里直接改 `DisabledPlugins` 字段。
       设置窗口若开着，`SettingsWindow.SyncPluginEnabled` 同步开关状态（否则用户点「保存」会把副屏刚改的覆盖回去）。
    ③ **布局条目按「插件状态」判定存亡**（`Core/Settings/LayoutItemMerge`，有单测）：保存布局时页面只能报
       「现在渲染出来的卡片」，宿主按禁用名单 / 已安装名单区分两种缺席 —— 用户明确禁用的 → 位置清掉；
       只是这次没渲染出来的（加载失败 / 刷新竞态）→ **保留**原位置。**不按「清单里少了谁」直接删**。
    新卡片的初始位置用 `engine.placeNewCard`（纯逻辑有单测）找不重叠的空位，不许在前端手写坐标。
  - **自由布局缩放下限 = manifest `minSize` 说了算**（2026-12-17，纯逻辑 `engine.resizeFloor` 有单测）：
    声明了 minSize 的插件以声明值为限（插件自认「再小也能用」）；不声明才用「内容自然高度」兜底。
    不许改回「与内容自然高度取大」——那会把自适应内容（天气的降级阶梯）锁死在当前变体，
    拖不下去且时好时坏（靠上报滞后钻空子，2026-12-17 真机）。缩放下限逐帧取，不许手势开始时冻结。
  - **App 层（WPF）不写可测逻辑**：设置页与 App 里的**纯逻辑必须下沉到 `ScreenMate.Core` / `ScreenMate.Plugins`**，
    页面只留「读控件 → 调纯逻辑 → 回填控件」的胶水与展示文案。
    理由：App 层没有任何自动化测试（测试项目只引用 Core/Content/Plugins），
    写在 `UserControl` 里的逻辑等于没有回归网——v1.2.0 的「设置保存崩溃」就是这么漏出去的。
    规矩：**新增/修改一段 UI 逻辑时，同步把纯逻辑搬进 Core/Plugins 并补单测**；
    已经搬走的见 `Core/Secrets/SecretProbe.cs`、`Plugins/PluginSettingValue.cs`、
    `Core/Settings/Scene.TryValidateName`、`Core/Settings/SceneSchedule.TryParseTime`。
    需要留 WPF 依赖的（控件树、文件对话框、Process.Start）才允许留在 App 层
  - **设置保存一律走「写时复制」草稿**（docs/design/31）：
    界面改动先写到**草稿**（`SettingsMutator.SaveDraft` / `SaveAndCommit`，与后台写入同一把锁），写盘成功才提交为生效值。
    **禁止**直接 `Capture(生效设置)` 或 `Store.Save(生效设置)`——
    ① 写盘失败会污染生效中的设置（用户看到的与实际生效的对不上）；
    ② 变更判定（如「换副屏了 → 重启接管」）需要 before/after **两个不同的对象**，
    传同一个引用会让判定恒为 false（真机 bug：换副屏后接管不迁移）。
    **提交用拷值不换引用**（`AppSettingsClone.CopyInto`）：组合根把生效设置的引用交给了 `PluginService`，
    换引用会让它们手里的对象与生效值分叉。
  - **`GetClipCursor` 的读数不能当回归判据**（2026-12-03 踩过）：智能/保守模式下裁剪矩形是
    **分段 + 动态**的——光标在接缝纵向带内 → 内缩矩形；带外（角落）→ 完整主屏；
    内缩量还随逼近逐档放松（2826 → 2878）、随会话内最大光标墨迹变化。
    同一个功能，鼠标停在不同 y 上读数就不同 → 硬断言只能写「裁剪矩形在主屏内」，
    「内缩多少」只做记录（`[INFO]`）。复现用 `tools/regression/cursor-boundary-probe.ps1`。
  - **变更判定一律下沉 Core**：`SettingsChangePlanner`（纯逻辑 + 单测），
    不要在 App 层写「改了 X 就要做 Y」的内联比较——那种判定没有回归网，
    且容易依赖「传进来的是不是同一个对象」这种脆弱前提
  - **生效设置只能经 `SettingsMutator` 写**（2026-12-04，docs/design/32）：
    改对象与写盘在同一把锁里、写盘失败回滚内存。**禁止**在别处直接改 `_appSettings` 字段或调
    `SettingsStore.Save`——后台线程（场景调度 / 自动接管策略）与 UI 线程会因此丢更新。
    **设置窗口的保存也走 `SettingsMutator.SaveAndCommit`**（2026-12-13）：以前是「`Save` 落盘 → 另行 `Commit`」，
    之间几毫秒里后台改动会被草稿覆盖 —— 现在草稿 + 落盘 + 提交在同一把锁里，此边界已消除。
  - **插件显示顺序只有一份实现**：`Plugins/PluginOrderResolver`（`Sort` / `EnabledInUiOrder`，有单测）。
    以前 App 层写了两份（组合根 + 设置窗口），都没测试。
    它是**副屏网格模式的卡片顺序**（页面按清单顺序排卡片）——设置里的「上移 / 下移」
    既改设置列表顺序、也改副屏网格顺序；自由布局下位置由布局编辑器的 `layout.json` 决定，与顺序无关。
  - **网络壁纸（2026-12-18 重做，docs/design/44）**：来源只留国内可达、零配置、无时政的四个条目
    （必应每日一图 `cn.bing.com` UHD + 小鸟壁纸 风景 / 小清新 / 萌宠；旧枚举 `PicsumRandom` / `NasaEpic`
    保留读取但归一化到新来源）。硬约束：
    ① **壁纸虚拟主机不走 `SetVirtualHostNameToFolderMapping`**（运行时改目录要刷新文档才生效 → 换来源 404 黑屏），
    由 `Hosting/WallpaperResourceServer` 经 `WebResourceRequested` 按当前素材根目录动态提供，
    路径越界拒绝用 `Content/WallpaperPathResolver`（有单测）；
    ② **换来源 / 刷新失败绝不先删旧缓存**：先用当前或兜底来源的可用缓存上屏，新批次校验成功后才
      `ClearExcept`（单测 `NetworkWallpaperCacheTests`）；关掉网络壁纸才清全部缓存；
    ③ **下载与复用都校验图片魔数 + 最小字节数**（拒收 HTML 错误页 / 空文件 / 坏缓存），
    只有当前计划拿到足够可用图（≥ min(4, 计划数)）才清计划外旧图；
    ④ 刷新失败按 15 / 30 / 60 分钟退避重试、成功 12 小时后刷新；定时刷新必须沿用最新设置快照（间隔 / 填充 / 顺序）；
    ⑤ `WallpaperHost.Apply` 只停定时器、不清 `_rotating`（否则运行时 apply 后轮播永久死掉）；
    ⑥ 设置页提供「立即刷新」与状态行（刷新的是已保存来源）。
  - **轮播间隔走 `Core/Settings/WallpaperInterval`**（纯逻辑有单测）：预设 + 自定义（秒 / 分钟 / 小时），
    预设只留常用的 5 档（1 / 5 / 10 / 30 分钟、1 小时），范围 5 秒 ~ 24 小时；
    存储仍是秒（`WallpaperIntervalSeconds`，不改 settings schema）。
  - **设计规范只有一份：docs/design/40**（2026-12-10 起；38 / 39 是过程记录）。
    下面几条是它里最容易被违反的硬线：
    ① **颜色取值只能引用 `Core/Themes/ThemeRamps.cs`**（官方 global token 色阶表），
       `ThemeTokens.cs` 里不写十六进制；每个 token 必须写 `Alias`（官方 alias 名）；
       官方没有的扩展逐条登记在 `ThemeTokens.Extensions`（不登记门禁会红）；
    ② **产物是生成的，不许手改**：`tokens.css` / `Tokens.{Light,Dark}.xaml` / `Metrics.xaml`
       由 `dotnet run --project tools/theme-gen -- --write` 生成，`ThemeArtifactTests` + check.ps1 断言一致；
    ③ **页面 / 样式里不许出现颜色字面量**（`tools/check-design.py` 扫）：
       WPF 用 `{DynamicResource XxxBrush}`、Web 用 `var(--xxx)`；
       **数据色（CPU / 内存 / GPU / 过热）也已经是 token**（`DataCpu` 等，取官方 palette 色阶），
       品牌色只在插件 manifest 里；
    ④ **尺寸不许跑到官方 ramp 之外**：页面里可以写字面量，但只能写 ramp 里的值
       （间距 2/4/6/8/10/12/16/20/24/28/32/36/40/48/52/56、圆角 2/4/6/8/12、描边 1/2/3/4、字号 12/14/18/20/28/40/68）；
    ⑤ 仪表盘**恒定深色玻璃层**（不跟随系统深浅色）+ 模糊（设置项可关）；
    ⑥ 强调色**填充**（`AccentBase`）与**文字**（`AccentForeground`）分开，文字那一档由 `ThemeAccent` 保证 ≥4.5:1。
  - **托盘菜单四条硬线**（2026-12-10，docs/design/40 §七）：
    ⓪ **菜单只留日常动作**（2026-12-12）：「日志」与「开发模式（模拟副屏）」不进托盘菜单，
       在 设置 → 关于 → 「开发者」区；「接管模式」也不进菜单 —— 左键点托盘图标即切换，
       图标两色（空心 / 实心）已标示状态，菜单里再放开关是冗余的（用户用不到 / 冗余的功能不占菜单）；
       **「托管应用 / 导入插件 / 内容预设」也不进菜单**（2026-12-13 用户要求：设置里都有、不算常用交互）
       —— 菜单只剩 刷新副屏 / 编辑布局 / 托管模式 / 选择副屏 / ─── / 设置 / 退出（设置紧挨退出上方）；
       **菜单回调先关菜单再执行**（弹层 HWND 会被模态文件对话框当 owner，关菜单时它被销毁
       → 对话框跟着闪退 —— 「导入插件」实测；现在 `FluentTrayMenu.Activate` 关完再经 Dispatcher 回调）；
    ① **内容只有一份**（`Core/Tray/TrayMenuBuilder`，纯逻辑有单测）；WPF 菜单与 WinForms 回退都只是画法，
       回退开关在「外观 → 托盘」；弹出失败自动回退；
    ② **定位用弹层窗口的真实矩形 + 物理像素 `SetWindowPos`**（自己按 DesiredSize × DPI 算会偏小 →
       翻转判断失效 → 菜单被屏幕底边切掉；真机踩过）；先量窗口、再落位；
    ③ **不碰 GDI**（历史事故：GDI 泄漏打满 10000 → 菜单画不出来）；阴影用 WPF 的 `DropShadowEffect`；
    ④ 菜单图标码位必须先渲染验证再登记（`TrayMenuGlyphs` + 单测核对 `tools/design/icon-glyphs.json`）；
    ⑤ **图标与文字必须光学对齐**（2026-12-11 离屏渲染实测）：Segoe Fluent Icons 的墨迹中心比同排 14px 正文
       高约 0.75 DIP → 图标列的字形要加光学对齐补偿外边距
       （托盘菜单：`TrayMenuIconOpticalMarginThickness` 1.5 / `TrayMenuCheckOpticalMarginThickness` 1 /
       `TrayMenuArrowOpticalMarginThickness`；横向排布：`IconOpticalMarginThickness` 2.5），
       补偿后残差 ≤ 0.06 DIP；**换字形 / 换字号要重量**（离屏渲染量墨迹中心，别靠肉眼估；docs/design/40 §四.7）。
  - **WPF 动效三条硬线**（2026-12-10 实装，docs/design/40 §八）：
    ① **状态类视觉必须用离散 Setter**（选中底色 / 勾选 / 开关滑块位置）—— 只有**瞬时反馈**
       （悬停 / 按下 / 焦点环）才用动画。`Trigger.EnterActions` 不保证在模板首次应用时跑，
       靠动画到位会让「创建时就是开的」开关停在关的位置（实打实的错状态）；
    ② **不对 Background 做颜色动画**：XAML 里的画刷是冻结的共享实例 → 一律「叠加层 Border + Opacity 动画」；
    ③ 时长 / 曲线走标记扩展 `{themes:MotionDuration Token=…}` / `{themes:MotionEasing Token=…}`
       （Storyboard 不是 DependencyObject，用不了 DynamicResource）—— token 名写错 = 设置窗口打不开，
       由 `ThemeArtifactTests.MotionTokensReferencedFromXamlExist` 兜；系统关掉「动态效果」时
       `Motion` 返回 0 时长，`ThemeService` 在开关变化时重载 `Controls.xaml`（已解析的时长不会自己变）。
  - **高对比度走系统色**（2026-12-10，docs/design/40 §九）：每个颜色 token 必须在
    `Core/Themes/ThemeHighContrastMap` 里有系统色角色（单测断言「不许有漏登记的 token」），
    产物是生成的 `Themes/Tokens.HighContrast.xaml`（只引用 `SystemColors`，**不许有十六进制**）。
    中性交互态（悬停 / 按下 / 选中）落在 `Control` 而不是 `Highlight` —— 模板只换底色不换文字色。
  - **滚动条滑块定宽居中**（2026-12-10 实测）：ScrollViewer 的默认模板给竖直滚动条写死
    `Width = SystemParameters.VerticalScrollBarWidth`（17，**本地值压过样式**）→ 靠 Margin 算出来的滑块粗一倍；
    静止色用半透明 token `ScrollThumbRest`（窗口底色是 Mica，会采样到壁纸，不透明灰会与底色撞成同色而看不见）。
  - **图标规范**（docs/design/40 §4）：
    ① 宿主 chrome 一律 Segoe Fluent Icons 单色字形（尺寸 12/16/20/24），**不画 Path、不用 `✓`/`×`/`＋` 字符当图标**；
    ② **码位必须先渲染验证**（豆腐块只有肉眼能发现）再登记到 `tools/design/icon-glyphs.json`；
    ③ 插件图标走 manifest 的 `iconGlyph`（`icon` emoji 只作老插件回退，**宿主 chrome 不混排 emoji**）；
    ④ 托盘图标形状在 `Core/Tray/TrayIconShape.cs`（与应用图标同一套轮廓的单色版，有单测），
       `App/Tray/TrayIconRenderer.cs` 运行时按主题 / 强调色栅格化（两态同形、只靠颜色区分）；
       静态回退 `tray*.ico` 由 `tools/gen-tray-icon.ps1` 从同一个渲染器导出；
       **禁止 `Icon.FromHandle(bitmap.GetHicon())`**（句柄泄漏，docs/design/28）；
    ⑤ 应用图标 `assets/app.ico` 由 `tools/make-icons.ps1` 生成（两块屏叠放 + 副屏笑脸，无底板；
       **16/24/32 必须用专用简化版**、颜色只从 `ThemeRamps.cs` 读、笑脸位置按最大内切圆求解 —— 见 docs/design/40 §4.5）。
       ⚠️ 图标几何有两处实现（`make-icons.ps1` 的 SVG 与 `Core/Tray/TrayIconShape.cs`）——**改几何两处一起改**。
  - **WPF 的 Border 不许用 `RadiusCircular`（10000）**（2026-12-10 真机目检）：
    WPF 不会把超大圆角夹到半高 → 开关轨道画成**椭圆**；药丸 / 正圆用半高圆角资源
    （`ToggleTrackCorner` / `ToggleThumbCorner`，由度量 token 派生）。`RadiusCircular` 只给 Web/CSS。
  - **键盘焦点环是硬线**（docs/design/40 §七）：所有可聚焦控件都要有双层焦点环
    （外圈 2px `AccentForegroundBrush` + 内圈 1px `FocusInnerBrush`）—— 旧模板只给按钮 / 输入框加了，
    复选框 / 开关 / 下拉项 / 列表项 / 导航项都补齐了，别再删。
  - **副屏卡片外壳由宿主渲染**（2026-12-10）：卡片头（图标 + 标题）与空 / 加载 / 错误态都是宿主的，
    插件拿到的是**内容区**（`ctx.root`），插件不要自己画标题栏或外框。
  - **frame.html 的 `html, body { height: 100% }` 不许删**（2026-12-17，`PluginFrameHost.FrameBaseCss`）：
    `.sm-scope { height: 100% }` 的父链没有高度时百分比不解析 → 内容链全程 auto 高 →
    iframe（撑满卡片）里内容顶部对齐、下方大片空白（天气卡片「拖动就出现大空白」的真凶）。
    插件内容里 `height: 100%` 链同理都依赖它；量自然高度时靠 `data-fill=0` 临时脱钩（SDK `measureNaturalHeight`）。
  - **默认仪表盘**（2026-12-19，docs/design/47）：全新安装（settings.json 不存在）时
    `Core/Settings/DefaultDashboard.ApplyFresh` 按副屏 CSS 视口（物理像素 ÷ DPI/96，无副屏回退 1920×1080）生成
    默认布局（标准四卡 / 紧凑三列两套几何，竖屏回退网格）+ 默认外观 + 内置 5 插件顺序与启用 + 必应每日一图壁纸，
    **不主动写盘**（首次保存前每次启动重算）；设置 → 显示页「恢复默认仪表盘」调 `DefaultDashboard.Apply`
    （不动壁纸与第三方插件，经 `SettingsWindow.RestoreDefaultDashboard` 事务化：捕获全部页面草稿 →
    同一草稿内应用 → 落盘提交 → 重建插件状态 + 回填全部页面）。改默认几何 / 顺序只改 `DefaultDashboard`
    （纯逻辑有单测 `DefaultDashboardTests`）。
  - **卡片外观全局设置**（2026-12-16；2026-12-18 扩充；2026-12-19 默认值随默认仪表盘更新）：设置 → 外观 → 副屏仪表盘可调所有卡片的**底版不透明度**
    （**0%–100%**，默认 76%；0 = 完全透明）、**模糊程度**（0–60px，默认 30px，0 = 关闭）、**外框线显隐**（默认开）
    与**智能卡片底色**（默认开；docs/design/45、47）。
    智能底色硬约束：壁纸取色在页面侧（`js/card-tint.js` 纯逻辑 + node 单测；`backdrop.js` 同一次加载采样 64px），
    宿主只下发 `card.smart` / `opacity` / `fill`；派生底色的相对亮度**不得超过默认玻璃**（既有 token 对比度门禁继续成立），
    文字 / 描边 / 高光按壁纸平均色合成后的背景选浅 / 深极性并保证 ≥4.5:1；
    运行时变量（`--card-tint` / `--text-*` / `--glass-stroke*` / `--glass-text-shadow` / 语义色 / `--surface-overlay`）
    写在 `#grid` 上（**不写根节点**，不污染工具条 / 弹层）并经 `setThemeVars` 中继进插件 iframe，
    SDK 取消变量时必须 `removeProperty`；壁纸取色**始终做**（关闭智能底色时的前景保护也要用）：
    默认 token 不达标就适配（如 0% + 亮壁纸换深色字 + 浅色遮罩，天气场景 `--wx-scene-opacity` 同步衰减）；
    低不透明度（<70%）自动加文字阴影（默认 76% 不出现，深字用浅色阴影）；
    壁纸虚拟主机响应必须带 `Access-Control-Allow-Origin: https://screenmate.local`（canvas 读像素 / 预烤模糊的前提）；
    设计门禁 `RUNTIME_CSS_VARS` 已登记 `card-tint` / `glass-text-shadow`。
    取值 / 归一化 / 填充色拼接只在 Core 的 `CardAppearance`（有单测）；宿主随 `theme.json` 下发
    `card: { fill, blur, border }`，页面写 `--glass-fill` / `--glass-blur` + `body.sm-no-card-border`；
    模糊改动后 `CardBackdrop` 用新半径重烤（仍是一张预烤图，**不许退回每卡 backdrop-filter**）。
    `DashboardBlur` 只作旧设置兼容字段（无 `DashboardCardBlur` 时按它映射 30 / 0）。
  - **布局编辑器「自动整理」**（2026-12-16）：副屏底部工具条的「自动整理」按钮 →
    纯算法 `layout-engine.js` 的 `tidyLayout`（有单测）：浮层（与其它卡片明显重叠的，如台灯）不动；
    其余卡片按行整理，统一外边距与间距（中位数取 4 的倍数，横竖共用）、行内对齐、跨行边缘对齐；
    整次整理可撤销。改算法必须带 `tests/frontend/layout-engine.test.mjs` 单测。
  - **规模化约束（2026-12-13，docs/research/10-scale-to-100-plugins.md）**——目标 100 张卡 + 4K@60：
    - **卡片玻璃质感是预烤的模糊纹理**（`--card-backdrop` + `background-attachment: fixed`，`js/backdrop.js`）；
      **禁止再给 `.plugin` 写 `backdrop-filter`**（每卡一次模糊，100 卡会打满 GPU）；换壁纸时只烘焙一次。
    - **每张卡的插件内容在独立源 iframe 里**（R8，2026-12-16 起取代旧的 Shadow DOM + blob 脚本运行时）：
      宿主 `WebResourceRequested` 生成 frame.html + 提供 sdk.js/tokens.css + 插件文件；iframe 自带 CSP；
      页面 CSP 的 `frame-src` 只留 `https://*.screenmate.local`（通配符只能是最左标签），`script-src` 不再要 `blob:`。
      布局高度：网格模式靠 SDK 上报自然内容高度定 iframe 高度，自由布局 iframe 撑满卡片；
      动画预算：iframe 内 SDK 上报是否在跑动画，页面 `effects.js` 按档位下发 `allowed`（SDK 负责暂停/恢复）。
    - **插件定时器一律用 `ctx.setInterval` / `ctx.clearInterval`**（宿主统一调度，页面遮挡自动暂停）；
      插件里不要裸调 `setInterval`（`onVisibilityChanged` 仍转发，但不再靠它暂停）。
      **回调的 `this` = 注册对象**（42 §4.2 契约，SDK 用 `fn.call(def)` 调）；内置插件一律再 `.bind(this)` 双保险
      —— 裸 `this` 回调曾在旧调度器下每拍抛 TypeError 被静默吞掉、时钟停在首帧（2026-12-16 真凶）；
      回归测试盯着「回调 this 必须是注册对象」与「时钟真的在走」（探针 `--plugins-probe` 会比对两帧文本）。
      **暂停/恢复只有一条通道**：iframe 内 `syncPaused` 把 `sm.visible` 与 `sm.paused` 合并后走 `setPaused`
      （恢复时平移 `next` 并重排 wake）；**不许再加第二条直写 `paused` 的路径**——
      R8 时两条通道各改一半，恢复不排 wake → 定时器（时钟/天气/用量）永久死掉（2026-12-16 修，回归测试
      `tests/frontend/plugin-frame-sdk.test.mjs`）。
    - **设置保存 / 插件变更后不许 `Navigate` / `Reload` 整页重载**：走 `DashboardHost.RefreshContent` /
      `SendRuntimeConfig` / `NotifyPluginsChanged` 事件，页面 `PluginHost.sync` 增量 mount / unmount / update。
      **清单同步时不许移动已有卡片节点**（不用 `appendChild` / `insertBefore` 重排）：移动 iframe 节点 =
      iframe 重新加载；旧实现启用排在中间的插件会把就绪卡片全重挂 → 整屏卡片变空白、只能重启
      （2026-12-19 真机）。卡片顺序用 CSS `order`（`plugin-host.js` `syncOnce`），`.grid` 是 grid 容器。
      自由布局自动补位（`dashboard.js` `applyLayout` / `ensureFreeLayoutEntries`）**先按 layout 落位再量矩形**，
      且**壁纸层不算避让障碍**（铺满整屏 = 处处重叠 → 新卡片叠到左上角被盖住）——见 docs/design/23 §4.9。
    - **数据桥**：SDK 单监听 + 微任务批量（`bridge.batch`）；宿主 `BridgeDispatcher` 支持批次、同批同方法去重
      （权限**逐条**校验）；`PluginSettingsStore` 读缓存 + 文件戳校验（UI 线程不做每插件同步读盘）。
    - **光效只有一个全屏低分辨率 canvas + 每卡 CSS 变量**（`--sm-light-*`，`js/effects.js`）；插件只能
      `ctx.light.set/clear` 自己的光源（≤4 个）；不要用 `mix-blend-mode` 叠在卡片上（会触发回读）。
      契约见 docs/design/42 §4.2（内置台灯示例已退役，平台能力保留）。
    - **暂停状态机**：宿主 `Coordinators/RuntimeStateCoordinator`（容器 `SurfaceVisibilityChanged` +
      `SystemStateWatcher` 的休眠/锁屏/电池信号）是 `visibilityChanged` / `powerState` 的**唯一发送方**，
      页面收到后暂停托管定时器 / 动画 / 光效、电池供电把动画预算减半。`DashboardReady` 要 `Resend()` 补发
      当前状态。不要在别处另发这两个事件。
    - **自适应布局**：`autoColumns` 上限 16 且按「单元格比例 + 最小可读尺寸（96×64）」打分
      （100 卡在 1440×900 逻辑屏 → 11 列）；卡片是 `container-type: inline-size` 容器，紧凑卡片
      （`@container (max-width: 10em)`）隐藏卡片头；插件用 `@container`（宽度）与 `onSizeChanged`
      （高度/紧凑态）自适应（clock / weather / sysmon 已示范）；manifest 可选 `minSize: {w,h}`（CSS px）
      约束自由布局缩小下限。改 `autoColumns` 要同步更新 `tests/frontend/layout-engine.test.mjs`。
    - **性能档位 `PerformanceTier`**（`performance` / `balanced` / `saver`，设置 → 外观）：页面按档位限制同时
      播放动画的卡片数（16 / 6 / 0）并开关光效与模糊（`ScreenEffects`）。改阈值时同步本文档与 docs/research/10。
    - **性能验证**：`ScreenMate.App.exe --perf-probe [n] [--size WxH]`（`--size` 是目标**物理像素**，
      带 CDP 指标；实际物理视口看报告 `viewport × dpr`）；批量对比用 `tools/perf-probe.ps1`
      （默认 1080p / 1440p / 3840×2160 / 4540×2160 四档，打印 `Vs4K` 面积比）；页面参数
      `?stress=N&perf=1` 暴露 `window.ScreenPerf.report()`；脚本同时汇总进程树内存（工作集 / 专用峰值）。
      实测与判据见 docs/research/10。
    - **自适应降级看门狗**：帧时间判定是纯逻辑 `src/frontend/js/watchdog-logic.js`（有 node 单测），
      `effects.js` 执行 —— 每 2s 窗口 p95 超 `max(22ms, 名义×1.75)` 连续 2 窗自动降一级（0→3：
      动画预算减半 → 停全部动画 → 关光效），连续 8 窗好帧回升一级；写 `data-perf-degrade` 并记日志。
      调阈值/加档位要同步改纯逻辑与单测，不要在 effects.js 里内联魔法数。

  - **设置窗口的界面基元**（2026-12，docs/design/39）：
    ① 页面**不许再拼 Grid 排标签**：用 `SettingRow`（标题 / 说明在左、控件在右）+ `SettingCardStyle` 卡片 +
      `SectionHeaderStyle` 分组标题；样式与基元都在 `App/Themes/Controls.xaml`、`App/Settings/SettingRow.cs`；
    ② 控件宽度只有三档：输入 / 下拉 `InputWidthValue`(260)、短输入 `InputWidthNarrowValue`(160)、
      按钮**按内容**（去掉所有固定 `Width`）；页面里不写标签列宽、不写字号、不写颜色字面量；
    ③ 二元设置用 `ToggleSwitchStyle`（不是 CheckBox）；危险动作用 `DangerButtonStyle`；
    ④ 页面说明走 `ISettingsPage.Description`（显示在页标题下）；内容列限宽用「`*` + `MaxWidth` 两列」；
    ⑤ 导航项 `Header` **必须是字符串**（界面冒烟靠 UIA 的 TreeItem 可访问名），图标走附加属性 `NavChrome.Glyph`；
    ⑥ 弹窗用 `ContentDialog`（按钮可访问名保持「确定 / 是 / 否」，默认与取消按钮是「否」）；
    ⑦ **导航图标的 Segoe Fluent Icons 码位必须先渲染验证**（豆腐块只有肉眼能发现）。
  - **设置页文案六条硬线**（2026-12-12 用户要求，docs/design/40 §七「文案规范」）：
    ① 页标题下的描述只说「这一页管什么」，一句话；
    ② 行说明只说「这个设置是干什么的」，**原理 / 取舍 / 例外一律进 `DetailsExpander`（技术细节，默认收起）**；
    ③ 状态提示（hint）一行说完，且**不重复**行说明（同一件事只说一次）；
    ④ **不甩术语**（MPO、DPAPI、逻辑像素…）：要么用一句人话替代，要么收进技术细节区；
    ⑤ **托盘气泡简短 + 一点人格感**（`副屏接上了，交给我。` / `副屏断开了，先回正常模式。`），
       不写「已自动接管副屏」这种流水账；**气泡标题已经是产品名，正文里不要再重复一遍**
       （`ScreenMate 已在运行，托盘图标就是它。` → `已经开着 —— 托盘图标就是我。`）；
    ⑥ **不许留过时信息**（改了页面名 / 功能名要同步改引用它的地方）。
    新增组件 `DetailsExpander` 已登记进 docs/design/40 §七的组件清单（先改文档、再改代码）。
  - **WPF 控件模板的三条硬规矩**（2026-12 实测，docs/design/39 §六）：
    ① **`ScrollBar` 模板不要给 `PART_Track` 加 `Maximum / Value / ViewportSize` 的 `TemplateBinding`**——
       `ScrollBar` 在 `OnApplyTemplate` 里用代码接线，加了绑定拖动反而失效（实测 `ScrollBar.Value` 恒为 0）；
    ② **Aero2 的 `ComboBox` 不吃 `Background`** → 深色主题下必须自绘模板；本项目只用 `IsEditable=False`；
    ③ **隐式 `TextBlock` 样式不要设 `LineHeight`**（会裁掉单独放大字号的文本块）；
    ④ **窗口表面用资源 `SurfaceWindowBrush`**（材质可用时半透明，否则实心），**不要一次性改根容器 Background**
       （断 `DynamicResource` → 主题切换后底色停在旧主题）。
  - **系统主题与强调色的取法**（2026-12-09 实锤）：
    ⓪ **强调色模式**（`AccentMode`，2026-12-12）：`system`（跟随系统，默认）/ `custom`（`AccentColor`，
       预设色块（`ThemeAccentPresets`，取值全部引用 `ThemeRamps`）或手输 `#RRGGBB`）；
       **自定义优先于注册表读数**，高对比度下两者都不看（全走系统配色）；
    ① 深浅色 = `HKCU\…\Themes\Personalize\AppsUseLightTheme`（DWORD，1 = 浅色）；
    ② 强调色 = `HKCU\…\Explorer\Accent\AccentPalette`（二进制调色板），
       **取第 4 项（索引 3）**，每个 DWORD 是 **`0x00BBGGRR` 序（低字节是红）**；
    ③ **Win32 没有 `SPI_GETACCENTCOLOR`**（`0x2000` 是 `SPI_GETFOREGROUNDLOCKTIMEOUT`）——
       拿它当颜色读会读到超时值；
    ④ 系统主题变化用**隐藏 HwndSource 收 `WM_SETTINGCHANGE`**（`Microsoft.Win32.SystemEvents`
       不在 WindowsDesktop 共享框架里，引它要新增依赖）。
  - **WPF 主题相关的三条坑**：
    ① **XAML 里定义的画刷是冻结的共享实例**，改不了 `Color` → 运行时换色要**新建画刷放顶层资源**
       （顶层优先于合并字典）；
    ② WPF 的 XAML 编译器**不认 `x:Double`** → 数值资源用 `sys:Double`
       （`xmlns:sys="clr-namespace:System;assembly=mscorlib"`）；
    ③ **属性只认对应类型的资源**：`FontWeight` 只认 `FontWeight` 类型（把 Double 的 600 丢给它
       → “600 不是有效值” → XAML 加载直接抛异常、设置窗口打不开）；`DynamicResource` 传过去的是
       **装箱对象**，`TypeConverter` 只对字符串生效；
    ④ **TextBlock 的默认 `Foreground` 是黑色** → 深色主题必须给 `Window` 设
       `Foreground="{DynamicResource TextPrimaryBrush}"`，否则没写 `Foreground` 的标签在深底上看不见。
  - **Win11 材质（Mica）三条硬约束**（2026-12-09，docs/design/38 §七）：
    ① `DwmSetWindowAttribute` 在 Win10 上返回 `E_INVALIDARG`（**不抛异常**）→ 必须看返回值，
       失败就降级为实心表面（**没有材质时表面不能半透明**，否则露出一片灰底）；
    ② 材质需要 Win11 22H2（build 22621+），`app.manifest` **不抬最低版本**，靠运行时判断；
    ③ WPF **不能用 `AllowsTransparency=true`**（分层窗口不支持 DWM backdrop）→ 材质要透出来，
       根容器背景改成半透明即可（窗口本身保持不透明）。
  - **兼容引擎是多线程的**（2026-12-04，docs/design/32）：`CompatDisplayEngine` 的 public 入口全部在
    `_gate` 下执行，private 方法默认调用方已持锁。三条硬规矩：
    ① **不许持锁 await**（上屏 / 撤容器在锁外）；② 锁内只调纯 sink 与自带锁的 Win32 封装；
    ③ **会回调宿主 UI 的（`_onTampered`）必须锁外发**（否则 ThreadPool 等 UI、UI 等锁）。
  - **接管状态迁移必须串行**（2026-12-04，docs/design/32）：`TakeoverController` 的 public 迁移方法先
    `await _transition.WaitAsync()`，内部实现拆成 `…CoreAsync`（不再自己拿锁）。
    **已持锁的路径里不得再调任何 public 迁移方法**。高频轮询（`ReassertCursorClip` / `ContainCursor`）
    与 `SetInputMode` / `SetLayoutEditMode` 不在闸门里。
  - **WebView2 顶层导航只许停在虚拟主机上**（2026-12-04，docs/design/32；2026-12-16 R8 后收窄）：
    `NavigationStarting` 拦非虚拟主机（只许内置/数据/壁纸主机，`screenmate.user.local` 已删）、
    `NewWindowRequested` 一律拦、`index.html` 带 CSP（`script-src` 只许 'self'、`frame-src` 只许插件子域）。
    插件 iframe 由 `PluginFrameHost` 的 `NavigationStarting` 守卫（只许停在它自己的 `/__sm/frame.html`）。
    改 CSP 前先看诊断模式自检的 `csp` 字段（违规事件记录）。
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
    ④′ **位置内缩只补偿「真正会被画出来」的墨迹**（docs/design/35）：
       内缩量 = 真正会越过接缝的那部分墨迹宽度，**不是光标形状的墨迹宽度**。
       应用接管鼠标并**隐藏**系统光标时（游戏 / Unity / 远程桌面）屏幕上零墨迹 →
       内缩 = 0 → **主屏接缝处不再有「一个鼠标宽」的死区**（旧逻辑白留死区，且碎片本来也不会出现）。
       可见性用 `GetCursorInfo` 的 `CURSOR_SHOWING` 位判（`ICursorVisibilityProvider`）；
       **读不到状态 → 保守按「可见」处理**（宁可留死区也不冒碎片）。
       光标不可见期间**不换图、不还原**已装的裁剪变体（隐藏态下句柄不可信；
       应用恢复显示时若用系统光标，显示的就是我们裁过的版本 → 不漏那一帧）。
    ⑤ **光标图像边界**（`CursorBoundary` + `SeamClipPlanner` + 设置「光标在主屏边缘的行为」）：前三层都只管**位置**，
       而 `ClipCursor` 也只管位置 —— 光标贴边时整张位图会画到隔壁屏上（用户看到的「副屏左边缘一块光标碎片」）。
       **这一层有四个选项（自动 + 三种策略；v1.5.1 起重构为「接缝裁剪光标」，docs/design/21-seam-clipped-cursor.md）**：
       - 「自动」（**默认，推荐**）：不是第四种策略，而是按系统 MPO 状态挑 —— 没开 MPO → 「精确」，开着 → 「智能」。
         **只解算不回写设置**（`CursorBoundaryModes.ResolveEffective`）：以前启动时把解算结果写回 settings，
         第一次保存后「自动」就被固化成「智能」，设置页再也看不到自动（2026-12-12 修）。
       - 「保守」：裁剪矩形在**与其它显示器相邻的边**上按**光标墨迹范围**内缩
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
    （响应 `WM_SETCURSOR`）改回去 → 跟它抢时序必输（docs/archive/20 的 8 连败）。
    现行解法是**不抢时序**：把位图在接缝侧裁透明（见上 ⑤），「画什么」由我们说了算。
    **根治**（可选；**改系统注册表要先问用户**）：关 MPO（`HKLM\SOFTWARE\Microsoft\Windows\Dwm` →
    DWORD `OverlayTestMode=5` + 重启，NVIDIA/微软官方方案）→ 光标由 DWM 合成、Windows 自己按输出裁剪。
    → 设置项「自动（推荐）」按 MPO 状态选策略（MPO 关→精确；MPO 开→智能=接缝裁剪位图）；
    探测见 `MultiPlaneOverlayProbe`，状态与修复指引直接显示在设置页里。
    - **「虚拟接缝」是根治路线，但缝要用户手动拖**（docs/design/34）：
      造「碎片墓地」的几何成立，但现代 Windows **不允许程序化改显示的横向位置**
      （`ChangeDisplaySettingsEx` 返回成功却不动；`SetDisplayConfig` 只能改纵向偏移，横向由系统派生）
      → 缝由用户在「设置 → 系统 → 显示」里把副屏往外拖（一次性、可撤销、不碰注册表）；
      程序检测到缝宽 G 后，内缩量改成 `max(0, 墨迹 − G)`（`SeamCursorPolicy.ApplyGap`）
      → **死区与漏出同时为零**。
    - **「自绘接管光标绘制权」路线已被历史实验证伪**（docs/archive/20 战报 #2/#3/#7/#8，
      2026-12-06 又用 `--cursor-hide-test` 复核）：`MagShowSystemCursor` 只在有 MAG_FILTER 宿主窗口时生效，
      **且鼠标一动就被应用的 `SetCursor` 恢复**；1ms 补隐藏循环追不上硬件平面的即时绘制；
      硬件光标平面在所有窗口之上，自绘盖不住 → **不要再实现它**。
    - 结论：**不动注册表 / 不改显示配置的前提下，「应用用私有光标位图接管鼠标」这一格
      物理上只剩「死区 ↔ 漏出」一个取舍**（docs/design/36）。
    - **Win32 的 `DEVMODE` 实际大小由系统给**（本机 `dmSize=188`，与新 SDK 头文件的 228 不一致）→
      只能按稳定偏移（`dmFields`=72、位置=76/80）打补丁，别写死结构体。
  - **CCD（`QueryDisplayConfig` / `SetDisplayConfig`）的数组必须按字节处理，不要用结构体往返**（docs/design/37 §八）：
  本机实测 `DISPLAYCONFIG_MODE_INFO` 的真实布局是 **stride = 64、union 在偏移 16**（SDK 头文件是 56 / 8），
  `DISPLAYCONFIG_PATH_INFO` 的真实 stride 是 **72**（结构体封送算出来是 68）。
  用 `Marshal.PtrToStructure` 往返会把 `position` 写到错位置 → **改错屏**或 `SetDisplayConfig` 直接失败。
  做法：**自检布局**（解析结果必须与 `EnumDisplayMonitors` 的矩形集合一致）→ **只按字节改 `position` 的两个 int32**，其余原样保留。
  改显示配置属红线（`SDC_APPLY`），探针一律只用 `SDC_VALIDATE`（只校验不生效）；真正应用时**不传 `SDC_SAVE_TO_DATABASE`**（临时配置，重启即恢复用户原布局）
- **接管期间默认启用「无接缝布局」**（docs/design/37，2026-12-07 真机验证通过）：
  把副屏在虚拟桌面上挪到与主屏**不共享任何一条边**的位置（**只改纵向**；实测横向位置被 Windows 当派生量忽略）。
  主屏四条边的外侧就不属于任何显示器 → 硬件光标平面没有屏幕可画越界的墨迹 →
  **碎片物理上不存在，且不需要任何位置内缩（死区为零）**；**与应用是否接管鼠标、用什么光标完全无关**
  （这是 21/35/36 都做不到的那一格：文明 6 用私有光标，死区 48 物理像素）。
  - **只覆盖「副屏在主屏左 / 右」**（挪纵向让纵向范围不重叠 → 只在一个角相接）；
    副屏在主屏**正上 / 正下方且横向有重叠**时只挪纵向消不掉 → `SeamFreePlan.CannotFix` → 保持现有接缝防护。
  - **改显示配置是红线**：应用时**绝不传 `SDC_SAVE_TO_DATABASE`**（临时配置 → 重启即恢复用户原布局）；
    应用前先写字节级还原记录；启动时发现遗留记录先还原**并重新枚举拓扑**；
    看门狗子进程在主进程退出时顺带还原；**应用后必须验证**（Windows 可能重排）——仍共享边就立刻还原并回退；
    应用 / 还原引发的拓扑事件要**抑制对账**（否则会把用户的「手动退出」当成拓扑变化又自动接管回去）。
  - **过界手势 / 布局编辑期间的光标跨屏靠「推力检测」**（`DisplayArrangementService.WarpIfStranded`）：
    **Windows 把光标限制在显示器矩形的并集内**（实测 `SetCursorPos(3000,900)` 被夹回 `2879`）→
    光标**永远进不了无人区**，不能靠「进无人区」触发。判据 = 鼠标钩子事件数在涨 +
    **过界方向**的坐标不动（另一轴会沿边界滑动）+ 正好在过界那条边上，连续 3 拍。
    落点 = 目标屏**朝向出发屏**的那条边（从左边缘出去落在目标右边缘，反之亦然）。
  - 设置项 `SeamFreeLayout`（默认 true）+ 命令行 `--no-seam-free`；`dev-sim` 不动；只支持一块副屏。
- **`ClipCursor` 不会随进程退出自动解除**（2026-12-05 真机：杀进程后鼠标卡在主屏边缘，backlog R9）：
  解除必须传 NULL（`IntPtr.Zero`）；**退出路径与看门狗双兜底**
  （`Win32CursorClipper.ReleaseIfHeld` 只在我们装着裁剪时解除 + `CursorGuard` 在主进程死后无条件解除）；
  `CursorGuard.Start` 幂等（一个进程守到主进程退出），**进接管就拉起**——
  以前只有「换系统光标 / 挪显示布局」才拉，保守模式 + 副屏竖放时强杀没人兜底。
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
    - 编辑模式 = 托盘「编辑布局」→ **挂起光标裁剪**（不然够不到副屏），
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
  - **「保存」只保存，不关窗**（2026-12-11 用户决定）：设置窗口是常驻的非模态窗口，
    点「保存」写盘 + 提交生效值后**留在原地**（可以接着改下一项再保存）；
    「取消」= 关闭且不保存。场景「应用此预设」同理**不关窗**。
    导航项（2026-12-11）：常规 / 外观 / 副屏 / **显示** / 壁纸 / 插件 / 关于
    （「场景」并进「显示」页的「内容预设」区；「定时」功能已整体删除）
  - **插件设置类型 `places`**（2026-12-18，docs/design/42 §2.2）：数组 1..8 项（`{kind:"auto"}` 至多一个、
    需 `allowAuto`；`{kind:"place",name,region,lat,lon}`），宿主渲染 `PlaceListEditor` + 候选搜索（NetProxy）；
    旧逗号字符串兼容读取、保存升级为数组。
  - **插件 manifest 可选字段**：`icon`（emoji/图标文字）与 `description`（一句话说明），
    用来在设置菜单里区分插件；设置项可选 `description`（行说明）与 `optionLabels`（select 显示名，
    存储仍是原始 option 值），缺省也能正常加载（插件 API 版本不变）
  - **插件规范唯一权威 = `docs/design/42`**（2026-12-16 制定；02 是开发视角细节，冲突以 42 为准）：
    manifest 必填元信息（`author` / `license` / `category` / `minSize` / `permissions` / `iconGlyph` / 严格 semver）、
    能力白名单 `time / system-stats / net / tray`、密钥声明必须 `hosts` + `urlPrefixes`；
    运行时契约新增 `ctx.plugin` / `ctx.storage`（按插件分文件、取代共享 `localStorage`）/ `ctx.appearance`，
    且 `start()` 后宿主补发当前状态（尺寸 / 外观 / 输入模式 / 可见性）；
    主题：副屏恒定深色玻璃，**颜色只来自 CSS token 或 manifest `theme.providers`**（JS/CSS 不写颜色字面量）；
    安全：禁裸 `setInterval` / `fetch` / `localStorage` / `document.cookie` / `eval` 等，插件包禁可执行文件类型；
    **门禁 `tools/check-plugins.py`（已接入 `tools/check.ps1`）**——改规范先改 42，再改解析/门禁/内置插件/模板。
    R8 隔离已落地（2026-12-16，每插件独立源 iframe + 宿主按消息来源反推 pluginId；见 docs/archive/11-plugin-market.md §6.2）
  - **开机自启 = 静默启动（`--silent`）**（2026-12-16）：`StartupService` 写 Run 值自动带 `--silent`
    （旧值启动时 `EnsureSilentFlag` 幂等补上，保留原有参数）。静默会话里不弹欢迎引导、
    顺利类状态播报不弹托盘气泡 —— 气泡分两类（出口只有 `App/Tray/TrayNotifier` 一处）：
    `Status`（顺利/状态播报，静默时吞）与 `Always`（问题 / 异常 /「必须有回应」的应答，任何模式都弹）；
    新增气泡先想清楚归哪类。
  - **托盘应用不能在任务栏留空白窗口条目**：后台用的 `HwndSource`（热键接收窗口等）默认是普通顶层窗口，
    即使摆在 (-32000,-32000) 也会占一个任务栏位置 → 必须加 `WS_EX_TOOLWINDOW`（工具窗口不进任务栏/Alt+Tab），
    且**创建时就带**（`HwndSourceParameters.ExtendedWindowStyle`；默认 `WindowStyle` 含 `WS_VISIBLE`，
    「先建普通窗口、事后补样式」会让任务栏按钮闪一下，开机自启时最明显）。
    真窗口（设置/欢迎引导/容器）该出现就出现
  - **托盘信息区是宿主的能力，插件只提供内容**（docs/archive/25 + **29**，v1.8.0 → v1.9.0 回退）：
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
    - **条形必须用等宽字形**：用 `=`(U+003D) + `−`(U+2212 数学减号) + `>`(U+003E 大于号)——
      实测（GDI 9pt，Segoe UI / Segoe UI Variable Text / MS Shell Dlg 2 / Tahoma）
      这三个**四种字体全部等宽**（advance 8.21 / 8.73px）；
      **不能用 ASCII `-`**（比 `=` 窄 3.4~4.4px/字形 → 8 格差 27px → 列会歪），
      **不能用 `■`+`□`**（差 3.09px/字形，这正是 v1.5.0
      「三类信息都对不齐」的元凶），**也不能用 `█`+`░`**（Segoe UI Variable 下差 1px/字形）；
      （v1.9.0~v1.9.2 用过 `█`+`▒`，虽然等宽但块状字形笨重、占地方 → v1.9.3 换成 `=`+`−`）；
    - **条形用 `>` 标出「正在消耗的那一格」**（2026-12-05 用户要求）：8 格要吃满一格才变 `=`
      → 看不出「正消耗到哪一格」；现在「吃满的格子 = `=`、正在被消耗的那一格 = `>`、没动的 = `−`」
      （`>` 与 `=`/`−` 严格等宽，列不会歪）；条形与百分比用同一个取整值
      → 99.6% 不会出现「数字写 `--%`（用光）但条形还差一格」的矛盾；
    - **百分比单元格恒为「2 字符 + %」**：**两位补零**（`06%` / `43%` / `99%`）而不是右对齐补空格
      （空格在前会让各行数字起点不同）→ 数字列严格对齐；
      **用光（100%）写 `--%`**（占满两位数字的宽度，列不会歪；代价是该行窄 ≈3.3px，
      与 `%` 号的残差同量级）；
      紧跟的 `%` 比数字宽（9.82 vs 6.47px）→ `%` 号有 ≤2.4px 残差（比例字体的天花板）；
      **保留 `%`**（裸数字容易被误读）；
    - **标题（厂商名）必须放在条形之后**（放前面会把条形列顶歪），
      且**分区的每一行都写全厂商名**（2026-12-04 用户要求：
      同一家厂商有两个额度窗口时——MiniMax 的 5h + 周——第二行省略厂商名就看不出归属谁）；
    - **提示里没有模式行**（2026-12-04 用户决定）：原先第一行是「ScreenMate — 接管模式已启用」，
      但托盘图标本身就分接管 / 空闲两套图 → 模式一眼可辨，文字既冗余又吃 127 字符预算 →
      **删掉**（`TrayTooltipText.Compose(sections)` 没有 modeLine 参数）；
      没有任何内容时写占位文字「ScreenMate」（否则悬停什么都不显示）；
    - **厂商名/标题列用空格补齐到最宽的厂商名**（2026-12-05 用户要求）→ 后面的标签列近似对齐；
      比例字体（M 10.78 / i 2.91）→ 只是**近似**对齐，不是像素级对齐；
      补空格会吃 127 字符预算 → **补齐导致丢行时自动退回不补齐**（内容优先于对齐）；
    - **两条硬约束**（实测）：`NotifyIcon.Text` 总长 **≤127 字符**（.NET 6+ 超长抛异常）；
      单行 **≤47 半角字符**（shell 按词折行，红线约 50）→ 超宽行会被拦腰折断、条形被甩到下一行；
    - **装不下时丢尾部行 + 标 `…`**（按分区顺序装入，先到先得）；
    - **多行靠 `\n`**（系统托盘自带按钮的 szTip 就是多行，v1.5.0 真机确认）；
    - **低额度用行尾 `⚠`**（系统 tooltip 没颜色，只能用符号；⚠ 渲染成彩色 emoji，不影响列对齐）；
    - **溢出区照样显示（2026-12-03 真机确认）**：图标折叠进「^」时，系统 tooltip **照常弹出**
      （docs/design/29 实测 + 用户截图）；docs/archive/24 当年的「不出现」结论是错的 →
      **hover 触发的行为不能用合成鼠标测**（Win11 弹层是 XAML island，只认真实指针移动）；
      可靠的校验手段 = **读 UIA 可访问名**（legacy 图标的 accessible Name 就是 `NotifyIcon.Text` 全文）；
    - **WinForms 的异常绝不能让它弹自己的错误对话框**（docs/archive/27）：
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
  - **`--edit-layout`**：启动后直接进入「编辑布局」模式（调试 / 自动化验证布局链路用）
- **有外接屏时用真机回归脚本**：`tools/regression/real-screen-regression.ps1 -Phase basic|hosted|zorder|interact|hotplug-*`（可加 `-Exe dist\ScreenMate\ScreenMate.App.exe` 验发布版），清单与结果见 docs/research/05-real-screen-regression.md
- **自动更新**：`tools/pack.ps1 -Version x.y.z` 产出安装包 + 更新包 + 版本索引（需全局工具 `vpk`，版本与 Velopack 包一致）；不依赖 GitHub 的闭环验证用 `--update-now --update-source <目录>`，详见 docs/design/11-auto-update.md
- **发版流程**（打包 → 推 tag → 建 Release → 本机增量升级实测）：完整步骤、**必踩的六个坑**（tag 推晚了会变成 untagged → 客户端 404；重打包毁 delta 基包；正式实例占互斥体导致自检失败；WebView2 残留锁目录；GitHub 网络不稳要重试；别删远端 tag）与检查清单：**docs/design/30-release-process.md**
- 后续调研任务见 `docs/research/00-research-backlog.md`

## 目录结构约定（什么放哪）

```
ScreenMate/
├── AGENTS.md                  # 本规范（唯一，规范问题只看这里）
├── README.md                  # 产品定义与使用说明（面向人）
├── CHANGELOG.md               # 已发布版本的变更记录（发版历史只在这里，不进 AGENTS.md）
├── global.json                # SDK 版本钉死（与 ci.yml 的 setup-dotnet 一致；升级时两处一起改）
├── ScreenMate.slnx            # 解决方案（.NET 10 新格式）
├── docs/
│   ├── README.md              # 文档索引（每篇文档的状态列在这里，新增文档要登记）
│   ├── design/                # 架构/设计文档（现行），命名 NN-主题.md（英文文件名）
│   ├── research/              # 调研笔记，命名 NN-主题.md（英文文件名）
│   ├── releases/              # 每次发版的用户向说明（release-notes-<版本>.md，入库）
│   └── archive/               # 已被取代的方案（保留决策历史，不要照着实现）
├── src/
│   ├── ScreenMate.App/        # WPF 主程序：托盘、容器窗口、设置窗口、组合根
│   │   ├── Hosting/           # 仪表盘宿主、数据桥、热键、容器表面
│   │   ├── Coordinators/      # 接线层协调器（拓扑对账 / 场景调度 / 布局编辑；组合根只做装配）
│   │   ├── Settings/          # 设置窗口各页面（UserControl）+ SettingRow 基元 + ContentDialog 弹窗
│   │   ├── Themes/            # 设计 token 产物（资源字典 + 控件样式）、主题服务、窗口材质、NavChrome
│   │   ├── Interop/           # Win32 封装（NativeMethods 按主题拆 partial：Cursor / Display / Gdi / Process / Window）
│   │   ├── Tray/              # 托盘图标
│   │   └── Windows/           # 副屏容器窗口（WebView2）+ 欢迎窗口
│   ├── ScreenMate.Core/       # 状态机、显示器引擎边界、设置存储（无 UI 依赖，可单测）
│   ├── ScreenMate.Content/    # 壁纸内容引擎、宿主窗口管理（Content/Hosting）
│   ├── ScreenMate.Plugins/    # 插件宿主、manifest 解析、安装器（导入/卸载/排序）、JS 桥
│   └── frontend/              # 仪表盘前端（HTML/JS/CSS + 插件 SDK）
├── plugins/                   # 内置插件（clock、calendar、sysmon、weather、token-usage）；用户插件在 %APPDATA%\ScreenMate\user-plugins\
├── templates/                 # 插件模板（plugin-template），随包输出到程序目录 templates\
├── tests/                     # 单元测试（ScreenMate.Tests，覆盖 Core / Content / Plugins 三层；App/WPF 层无自动化测试）
│   └── fixtures/              # 共享契约 fixture（如 token-usage 孪生解析器：C# 与 node 读同一份）
├── assets/                    # 托盘图标等静态资源（用到时再建）
└── tools/                     # 不随包分发
    ├── check.ps1              # **单一验证入口**（编译/单测/格式/前端单测/JS 语法/架构预算/主题产物/设计门禁/链接/覆盖率）
    ├── check-design.py        # 设计门禁（颜色字面量 / 尺寸越界 / 图标码位未验证）
    ├── theme-gen/             # 设计 token 产物生成器（--write 写产物 / --verify 校验）
    ├── gen-lunar-table.ps1    # 生成 / 校验月历插件内嵌农历年表（.NET ChineseLunisolarCalendar）
    ├── make-icons.ps1         # 生成应用图标 assets/app.ico（无头 Edge 栅格化 SVG；带小尺寸专用简化版）
    ├── gen-tray-icon.ps1      # 生成静态托盘图标 tray*.ico（调 `--tray-icon-ico`，与运行时同一渲染器）
    ├── design/icon-glyphs.json  # 已渲染验证过的 Segoe Fluent Icons 码位清单
    ├── check-links.py         # Markdown 内部链接检查
    ├── pack.ps1               # 打包（自包含发布目录 + Velopack 更新产物）
    ├── release.ps1            # **发版编排**（preflight → check → pack → tag → push（需确认）→ Release → 校验）
    ├── publish_github_release.py  # 建 GitHub Release + 传附件（`--verify` 只校验）
    ├── package-plugin.ps1     # 给插件作者打包 zip
    ├── regression/            # 真机回归（需真实副屏）
    ├── smoke/                 # 界面冒烟（需本机桌面；不入 CI）
    ├── emergency/              # 紧急脱困（解除光标裁剪 + 结束所有实例）
    └── archive/               # 已归档的 spike（VideoSpike）
```

命名与语言：

- 文档正文用中文；代码、命令、变量名、文档文件名用英文
- 文档文件名：英文小写-短横线（kebab-case）+ 两位序号前缀，如 `01-display-api-notes.md`
- 文档一律「结论先行」：先写结论/待决策，再写论据

## 何时清理

- 临时调研草稿的结论并入正式文档后，删除草稿
- 生成的图片/视频等产物放 `.pi/generated-*`，不进 git，定期清理
- **`dist/` 是产物目录，不是仓库的一部分**：发版说明与 `published-hashes.json` 已入库到
  `docs/releases/`（2026-12-04）。**留存策略（2026-12-13 用户确认）**：`*-Setup.exe` **不留本地**
  （GitHub Release 有原件、`published-hashes.json` 有哈希存档，要用再下载）；
  `*-full.nupkg` 是 Velopack 生成增量包的**基**（约 76MB/版本）——**不能删**，
  删了从旧版本升级的机器只能退全量 75MB 包；基包目前**只有这一份**（留在仓库目录里，用户决定不搬出），没备份。
- **不留空占位文件、不建空目录**：今天用不到的东西今天不建
- **文档被取代 → 移入 `docs/archive/`（不删）**：留在 `docs/design/` 里会被当成现行结论照着实现
  （v1.7.1→v1.9.0 期间「托盘浮窗」的文档就在设计目录里待着，而它的实现已经被删了）。
  文件头写明「已被谁取代 + 哪部分仍有效」，并在 `docs/archive/README.md` 与 `docs/README.md` 登记
- **新增/删除文档 → 同步更新 `docs/README.md` 索引**（状态列）
- **发版历史只写 `CHANGELOG.md`**：AGENTS.md 只回答「现在必须遵守什么」，
  不再往里追加版本流水账（2026-12-03 清理：删掉了 9KB 的单行版本历史）

## 验证

- **单一入口（本地与 CI 同一条路径）**：`powershell -NoProfile -ExecutionPolicy Bypass -File tools\check.ps1`
  → 编译（Release）→ .NET 单测 → 格式检查 → 前端单测 → **JS 语法检查** → **架构预算** → Markdown 链接检查；
  可用 `-SkipFormat` / `-SkipFrontend` / `-SkipLinks` / `-SkipArchitecture` 跳步，`-Coverage` 出覆盖率报表，
  `-Strict` 让「缺 node / python」算失败（CI 用）。**改完代码跑这一个就够**。
- 分步命令（与上面一一对应）：
  - 构建：`dotnet build ScreenMate.slnx`
  - 测试：`dotnet test`（900+ 项；**准确数字以 CI 输出为准，不要把数字写进本文件**——它会漂）
    + 前端单测 `node --test "tests/frontend/*.test.mjs"`（注意用 glob，`--test` 接目录会报 MODULE_NOT_FOUND）
  - 格式检查：`dotnet format ScreenMate.slnx --verify-no-changes`（**.editorconfig 是门禁不是装饰**；改法：`dotnet format ScreenMate.slnx`）
  - JS 语法：`node --check <每个 js/mjs>`（check.ps1 已批量做；插件 JS 出错只在 WebView2 里静默失败）
  - 链接检查：`python tools\check-links.py`（docs/ 与 README 的内部链接不得断）
  - 主题产物：`dotnet run --project tools/theme-gen -- --verify`（改了 `ThemeTokens` / `ThemeRamps` 之后先 `--write`）
  - 设计门禁：`python tools\check-design.py`（颜色字面量 / 尺寸不在官方 ramp 上 / 图标码位未验证）
- **CI**：`.github/workflows/ci.yml` **直接调 `tools/check.ps1 -Strict -Coverage`**（不再各写一遍 ——
  2026-12-04 之前两边漂移过一次：check.ps1 有链接检查而 CI 没有），另有一个「能出包」job；
  打包冒烟与真机回归不入 CI。
  SDK 版本**钉死**：仓库根 `global.json`（`10.0.404` + `rollForward: disable`）+ ci.yml 的 `setup-dotnet`。
  升级 SDK 时两处一起改并本地跑一遍 check.ps1（dotnet format 的行为随 SDK 变，浮动版本会让门禁忽红忽绿）；
  仓库根的 `.gitattributes`（`eol=lf`）是格式检查能成立的前提（否则 Windows runner 检出成 CRLF → 全量报错）
- **架构预算门禁**（check.ps1）：App 层单文件 > 600 行、组合根 `App.xaml.cs` > 1200 行就红
  （2026-12-13 从 1500 降下来：拆了启动编排 `SingleInstanceCoordinator` / 命令行更新 `UpdateCommandRunner` /
  开发模式 `DevModeCoordinator`，顺手把 `DpiAt` 纯逻辑下沉 Core、环境错误弹窗抽成 `Windows/EnvironmentErrorDialog`）。
  超了要么拆、要么在 PR 里明说为什么不动 —— **不要默默调大上限**。现状与下一批拆分候选见 docs/design/32。
- **诊断探针的分流只写在 `App/Diagnostics/ProbeDispatcher.cs`**：新增探针往那里加一条，
  **不要**再往 `App.xaml.cs` 里塞早退分支（组合根有 1200 行预算，探针与组合根无关）
- **界面冒烟（需本机真实桌面，不入 CI）**：`tools\smoke\*.ps1` —— 设置窗口页面构造 / 内容预设的校验弹窗 / 逐页截图；
  说明见 `tools/smoke/README.md`。**前提：没有 ScreenMate 实例在跑**（单实例互斥体）
- 运行自测：`ScreenMate.App.exe --takeover`（启动即接管）、`--settings`（启动即开设置窗口）、
  `--silent`（静默启动，开机自启项自带：不闪窗口、不弹欢迎引导与状态气泡）
- 打包：`powershell -NoProfile -ExecutionPolicy Bypass -File tools\pack.ps1 -Version x.y.z` → `dist\ScreenMate\`（发布目录）+ `dist\vp\`（Setup.exe / nupkg / releases.win-x64.json）；需全局工具 `vpk`（`dotnet tool install -g vpk --version 1.2.161`，版本须与 Velopack 包一致）。
  **发版说明写在 `docs\releases\release-notes-<版本>.md`（要入库）**，打包与建 Release 用同一份文件；见 docs/design/30
- 验证自动更新（不碰 GitHub）：装 `dist\vp\ScreenMate-<版本>-win-x64-Setup.exe`（静默参数是 `--silent`，**`/quiet` 无效** —— 会弹 GUI 向导并卡住；Setup 不留本地 → 用当次 `pack.ps1` 刚产出的，或去 GitHub Release 下载），再对本地目录跑 `ScreenMate.App.exe --update-now --update-source <dist\vp 绝对路径>`，看日志里的「[自更新]」与 `%LOCALAPPDATA%\ScreenMate\current\version.json`；方案见 docs/design/11-auto-update.md
- **打包插件**（给插件作者）：`powershell -NoProfile -ExecutionPolicy Bypass -File tools\package-plugin.ps1 -Path <插件目录>` → `dist\plugins\<id>_plugin-<version>.ScreenMate`（专有后缀，内容仍是 zip、manifest.json 在包根；双击即装 —— 文件关联由启动时幂等注册 HKCU，见 docs/design/41 同批说明）；现成插件清单见 `docs/plugin-catalog.md`
- 无外接屏时调试：`--dev-sim [n]`（模拟 n 块副屏，默认 1；容器切窗口化预览）、`--dev-sim-side <摆位>`（模拟副屏摆位：right / left / top / bottom / topright / topleft / bottomright / bottomleft，验证任意拼接方向的接缝几何）、`--dev-preview`（只显示仪表盘预览窗口，不接管）；托盘右键「开发：模拟副屏」可随时开关。方案与验证清单见 docs/research/03-headless-debugging.md
- **调试开关**：`--diagnostics`（或环境变量 `SCREENMATE_DIAGNOSTICS=1`）打开页面自检 / DevTools；默认不开（省启动时间、少刷日志）
- **托盘提示预览**：`--tray-preview`（旧名 `--usage-preview` 仍可用）把最终托盘提示文字**打到日志**（逐行带宽度估算，排版目检用；docs/design/29）
- **托盘图标渲染预览**：`ScreenMate.App.exe --tray-icon-preview [目录]`（在单实例互斥体之前分流）→ 把两态各尺寸（16/20/24/32）导成 PNG + 浅/深底对照图
  （`sheet-light.png` / `sheet-dark.png`），**不依赖任务栏**就能目检形状与配色（docs/design/40 §4.4）；
  不给目录则落到 `%LOCALAPPDATA%\ScreenMate\tray-icon-preview`
- **默认布局 / 外观截图探针**：`ScreenMate.App.exe --layout-shot <输出.png> [--css WxH] [--wallpaper <图>] [--layoutfile <布局json>] [--opacity N] [--blur N] [--border 0|1] [--smart 0|1] [--columns N] [--wait 毫秒] [--eval <js>]`
  （`Diagnostics/LayoutShotProbe.cs`，在单实例互斥体之前分流，不接管；用真实插件链路 + 真实数据渲染指定 CSS 视口的仪表盘并截图，
  meta 写 `<输出>.log`；每次启动删建 `%TEMP%\screenmate-layout-shot`，**不可并行**；调默认布局 / 卡片观感时用它回归，
  docs/design/47；天气等网络插件要留够 `--wait`）
- **托盘菜单渲染探针**：`ScreenMate.App.exe --tray-menu-probe`（在单实例互斥体之前分流）→ 弹一次**真实菜单**
  （走 `FluentTrayMenu` + `TrayMenuBuilder` 同一路径）在光标处，停 10 秒 → 配合截图逐像素核对
  描边 / 圆角 / 图标对齐；正式实例在跑时也能用（不受互斥体影响）
- **高对比度强制预览**：环境变量 `SCREENMATE_FORCE_HIGH_CONTRAST=1`（诊断用，正常运行时不存在）
  → 没开系统高对比度的机器上也能验证「颜色跟随系统色」这条分支（配合 `tools\smoke\settings-shots.ps1` 截图目检）
- **有外接屏时跑真机回归**：`powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/real-screen-regression.ps1 -Phase basic|hosted|zorder|interact|hotplug-*`（会接管光标，会临时改写 settings.json 并自动还原）。
  **两条硬规矩（2026-12-10 真机踩过）**：
  ① 收进程**只杀主实例**（看门狗子进程 `--cursor-guard` 也是 `ScreenMate.App`，按镜像名杀会把它一起杀掉 →
  没人还原显示布局，副屏停在「无接缝」位置回不来；脚本现在按命令行过滤 + 兜底跑一次 `--seam-restore`）；
  ② 接管期间副屏会被挪到无接缝位置，**期望值要在接管后重新枚举显示器**（否则容器覆盖 / 窗口守卫会误报 FAIL）。
- **托盘悬停回归**：`powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/tray-hover-check.ps1`（找托盘图标 → 读它的 **UIA 可访问名**（= NotifyIcon.Text 全文）→ 断言内容可读且长度 ≤127；**图标在溢出区时需要人工点开「^」弹层** —— Win11 的 XAML 弹层只认真实指针输入，合成点击打不开，脚本会明确提示；docs/design/29 + 30）
- **GDI 句柄泄漏自检**：`ScreenMate.App.exe --gdi-probe`（在单实例互斥体之前分流，不影响正在跑的实例）→ 逐段跑热路径**两轮**并打印增量，判据是「第二轮增量 ≤ 2」（一次性分配 / 懒缓存只在第一轮出现，卡 Δ=0 会误报）；**不收敛自动复测一轮再判**（瞬时抖动实测造出过 Δ3 假信号；真泄漏每轮都涨，复测照样不收敛）；退出码 1 = 有泄漏嫌疑；段内异常不连坐其它段；**CI 会话里「菜单重建」「光标换图」两段自动跳过**（无 shell 服务会话里动全局光标 / shell 资源会无规律硬崩、死点会漂移，2026-12-13 三次 CI 实测；防泄漏判据本体照跑，本地自检照跑，真机回归另有覆盖）；改了 Win32 互操作路径必跑，**CI 每次也跑这一步**（docs/design/28）
- **100 卡压测 / 插件链路探针**（docs/research/10）：`ScreenMate.App.exe --perf-probe [n]`（默认 100 张合成卡片；
  R8 后在临时目录生成 n 个真实插件目录走完整 iframe 链路，1920×1080 窗口基线，日志看 `[perf-probe] report`：
  帧时间 p50/p95、长任务、JS 堆）；`ScreenMate.App.exe --plugins-probe`（不接管、不进托盘，验证 5 个内置插件在
  iframe 隔离链路下能注册并渲染出内容——插件文本由宿主 `CollectFrameReportAsync` 代读；
  并隔 2.5 秒比对两帧时钟文本，`clock ticks: True` 才算托管定时器真的在走）。
  两者都在单实例互斥体之前分流，不影响正在跑的实例。
- **插件隔离探针**：`ScreenMate.App.exe --isolation-probe [n]`（在单实例互斥体之前分流）→ 自己起窗口建 n 个插件虚拟主机（`p-<id>.screenmate.local`，全部请求由 `WebResourceRequested` 返回）+ iframe，验证独立 origin / `e.Source` 归属 / 跨源隔离 / `CoreWebView2Frame.PostWebMessageAsJson` 推送；最后一行 `verdict PASS|FAIL`（退出码 1 = FAIL）。**R8 隔离实装以它为准**（方案与实测数据见 docs/archive/11-plugin-market.md §六）
- **换副屏迁移回归**：`powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/secondary-switch-check.ps1`（dev-sim 模拟两块副屏：设置里换副屏 → 接管中的容器要跟着迁；不需要真机）
- **托盘菜单抓帧**：`powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/grab-tray-menu-frames.ps1`（或双击同目录 `.cmd`；需正式实例在跑）→ 连抓菜单 40 帧到 `.pi/generated-tray/menu-frames/`，排查「菜单边框黑线」类渲染问题
- **接缝几何探针**：`ScreenMate.App.exe --display-probe`（**只读**，不改显示配置）→ 打印各屏虚拟桌面矩形、接缝方向与当前空洞宽度、**光标可见性**（应用隐藏光标时为“不可见”）、当前光标墨迹与**碎片落点判定**；真机核对死区/碎片时先跑它（docs/design/34 + 35）
- **无接缝布局探针**：`ScreenMate.App.exe --seam-probe`（**只读**，用 `SDC_VALIDATE` 只校验不生效）→ 打印 CCD 路径/source 模式、**自检出的结构体布局**（MODE stride 64 / union 偏移 16、PATH stride 72），并逐个校验候选布局是否被 Windows 接受（docs/design/37）
  - `--seam-apply <秒>`：**会临时修改显示配置**（红线，需用户点头）→ 应用「副屏挪到与主屏不共享边」→ 保持 N 秒供肉眼验证 → 自动还原；**不传 `SDC_SAVE_TO_DATABASE`**（用户原布局仍在数据库里，重启即恢复）+ 原始字节还原记录
  - `--seam-shift <dx>,<dy>,<秒>`：任意位移实验（验证横向 / 纵向到底哪个能程序化改；实测**横向改不动**）
  - `--seam-restore`：从还原记录 / 数据库还原
  - `--no-seam-free`：启动时关掉无接缝布局（退回旧行为）
- **托盘右键菜单回归**：`powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/tray-context-menu-check.ps1`（右键托盘图标 → 断言菜单窗口真的出现：Fluent 菜单是 `HwndWrapper*`，WinForms 回退是 `*WindowsForms*`；加 `-Shot <路径>` 截一张图供目检；docs/design/28）
- **托盘菜单预览（诊断）**：环境变量 `SCREENMATE_TRAY_MENU_PREVIEW=1` → 启动 3 秒后在光标处弹一次菜单
  （托盘图标在溢出区时合成点击打不开弹层，验证菜单形态 / 键盘导航 / 子菜单就靠它；正常运行时不存在）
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
