# 08 产品化收尾（内部可用版）

> 状态：**已确认并实现**（2026-11-18，M9；实测见文末）。M1–M8 把 v1 功能范围做齐了，本篇把「能用」变成「能日常用」：
> 首次运行引导、错误提示人话、日志易查、本地打包。**只产本地构建产物，不做任何公开分发**（发布到外部分发渠道前另行确认）。

## 结论（四件事）

1. **首次运行引导**：检测不到 `%APPDATA%\ScreenMate\settings.json` 即视为首次运行 → 弹「欢迎」小窗
   （三句要点：托盘一键接管 / Alt 过界 + Ctrl+Alt+M 紧急恢复 / 右键进设置配内容与场景），按钮「打开设置…」「开始使用」。
   只在第一次出现；删除 settings.json 后再见（合理：等于重置）。
2. **错误提示人话**：把关键失败路径的提示从「日志里见」改成用户能行动的话：
   - 紧急热键注册失败 → 托盘气球：「可能被其他程序占用，已用按键轮询兜底，可在设置里换组合键」（安全相关，必须可见）；
   - WebView2 运行时缺失（`WebView2RuntimeNotFoundException`）→ 弹窗提示下载安装（含官方下载地址），只提示一次；
   - 设置保存失败（磁盘/权限）→ 弹窗带原因，不再让异常打穿窗口。
3. **日志易查**：托盘右键加「打开日志目录」（explorer 打开 `%APPDATA%\ScreenMate\logs\`）。
   出问题时第一反应是「看日志」，入口必须一步可达。
4. **本地打包**：`tools/pack.ps1` → `dotnet publish` 自包含 win-x64 到 `dist\ScreenMate\` 并压成 `dist\ScreenMate-win-x64.zip`。
   自包含 = 拿去就能跑（不装 .NET 运行时）；WebView2 运行时 Win10/11 一般自带，缺失时走第 2 条的引导。
   `dist\` 进 .gitignore。版本号 0.1.0 写进 csproj。

## 模块归属

| 关注点 | 位置 |
|---|---|
| 欢迎窗 | `src/ScreenMate.App/Windows/WelcomeWindow.xaml(.cs)` |
| 首次运行判定 / 错误提示编排 | `src/ScreenMate.App/App.xaml.cs` |
| 托盘「打开日志目录」 | `src/ScreenMate.App/Tray/TrayIconController.cs` |
| 设置保存容错 | `src/ScreenMate.App/SettingsWindow.xaml.cs` |
| 打包脚本 | `tools/pack.ps1` |

## 验证

- 构建 + 全量单测（无新逻辑入 Core，回归为主）；
- 真机冒烟：临时移走 settings.json → 启动见「欢迎」窗（日志记录）→ 恢复；`pack.ps1` 产出 zip 且结构完整（web/ templates/ tray.ico 随包）。
- 发布边界：`dist\` 本地产物不进 git；**任何对外分发/发布另行征求用户确认**。

### 实测通过（2026-11-18）

1. 首次运行：移走 settings.json → 日志「首次运行：显示欢迎引导」→ 欢迎窗截图确认（引导文案 + 「打开设置…」「开始使用」按钮）；
2. `tools/pack.ps1` → `dist\ScreenMate\`（自包含 win-x64）+ `dist\ScreenMate-win-x64.zip`（约 71MB），
   web/（css/js/plugins）、templates/plugin-template、tray.ico 随包齐全；
3. 打包版独立运行冒烟：`dist\ScreenMate\ScreenMate.App.exe --dev-preview` → 6 插件加载、仪表盘自检、数据桥自检全绿；
4. 单测 117 项全过（回归）。

实现备注：`.ps1` 脚本含中文时必须存 **UTF-8 with BOM**，否则 Windows PowerShell 按 GBK 读、解析直接报错（已踩）。

## 不做（本轮）

- 自动更新、安装器（MSI/Setup）、代码签名；
- 多语言（先中文）；
- 崩溃上报/遥测（隐私敏感，v2 再议）。
