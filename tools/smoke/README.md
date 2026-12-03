# 界面冒烟脚本

> **这些脚本不入 CI**（需要真实桌面会话，UIA 行为在 runner 上不稳定），需要**本机手动跑**。
> 它们验证的是「自动化测不到的那一面」：WPF 设置窗口能否正常打开、页面能否构造、示例插件能不能一键安装。

## 前提

1. **没有 ScreenMate 实例在跑** —— 单实例互斥体占着时，被测程序启动即退出（脚本会明确报错，不会误杀你的正式实例）。
   托盘右键「退出」即可。
2. 被测程序是 **Debug 构建**（默认）或你指定的路径：
   `-Exe dist\ScreenMate\ScreenMate.App.exe` 可验发布产物。
3. 需要 WebView2 运行时（Win10/11 自带）。

## 脚本

| 脚本 | 验什么 | 会不会改用户数据 |
|---|---|---|
| `settings-pages.ps1` | 设置窗口左侧菜单逐个点开（壁纸 / 场景 / 定时 / 插件 / Token 用量）不崩，日志无 ERROR | 否（不点保存） |
| `settings-actions.ps1` | 场景创建（空名校验）、定时添加（时间格式校验）两条弹窗路径 | 否（只触发校验，不保存） |
| `plugin-examples.ps1` | 设置页「插件」页的示例插件区 + 一键安装链路 | **会**（往 `%APPDATA%\ScreenMate\user-plugins\` 装示例插件） |

## 跑法

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\smoke\settings-pages.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\smoke\settings-actions.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\smoke\plugin-examples.ps1
```

`settings-actions.ps1` 会截图存到 `.pi/generated-smoke/`（截图是产物，不进 git）。

## 与其它验证的关系

- 纯逻辑（Core / Content / Plugins / 前端布局引擎）→ `dotnet test` + `node --test`，见 `tools/check.ps1`；
- 真实副屏（接管 / 光标 / 宿主窗口 / 热插拔）→ `tools/regression/real-screen-regression.ps1`；
- 托盘 / GDI → `tools/regression/tray-*.ps1`、`gdi-usage-watch.ps1`；
- 发布产物 → `tools/pack.ps1` 的打包自检。

> 新增界面冒烟时放这里，并在本文件登记一行 —— 别放 `.pi/`（那里不进版本库，清一次就没了）。
