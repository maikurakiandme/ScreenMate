# 界面冒烟脚本

> **这些脚本不入 CI**（需要真实桌面会话，UIA 行为在 runner 上不稳定），需要**本机手动跑**。
> 它们验证的是「自动化测不到的那一面」：WPF 设置窗口能否正常打开、页面能否构造、示例插件能不能一键安装。

## 前提

1. **没有 ScreenMate 实例在跑** —— 单实例互斥体占着时，被测程序启动即退出（脚本会明确报错，不会误杀你的正式实例）。
   托盘右键「退出」即可。
2. 被测程序是 **Debug 构建**（默认）或你指定的路径：
   `-Exe dist\ScreenMate\ScreenMate.App.exe` 可验发布产物。
3. 需要 WebView2 运行时（Win10/11 自带）。
4. **注意**：如果 settings.json 里 `LastTakeoverIntent=true`，被测程序一启动就会**自动接管**，
   设置窗口会被摆在副屏并被全屏容器盖住 —— 脚本靠 UIA 驱动，不受影响；
   但截图截的是**设置窗口所在区域**（不是主屏），所以图里能看到窗口。

## 共用片段 `common.ps1`（2026-12-04）

三个脚本共用：等实例退出 / 启动 / 找设置窗口 / 日志比对 / 安全收尾。它同时修掉了三处真问题：

| 问题 | 后果 | 现在 |
|---|---|---|
| 找窗口用「进程的第一个顶层窗口」 | 接管模式下第一个是副屏容器（WebView2）→ 菜单项全部找不到 | 优先找**含导航树**的窗口 |
| 日志只检查「新创建的文件」 | 当天日志已存在就被跳过 → 「未见 ERROR」等于没查 | 按**行数快照**比对新增行（且 `ERROR` 区分大小写，避免把 `error=Unknown` 当异常） |
| 收尾强杀进程 | `ClipCursor` 是会话级的 → 接管模式下把用户鼠标关在主屏里 | 收尾无条件 `ClipCursor(NULL)`，并用「光标能否移到虚拟桌面远角」验证 |

另外 `Close-ModalDialog` 用来关校验提示框：**不要用 `SendKeys '{ENTER}'`**
——对话框已经关掉时回车会打到设置窗口的默认按钮（保存）上，窗口直接关闭，甚至误保存用户设置。

## 已知缺口

- `settings-actions.ps1` 的**用例 1（场景空名校验）**有时找不到提示框（对话框是挂在设置窗口子树里的
  嵌套 Window，按钮暴露不稳定）。用例 2（定时时间校验）正常。
  该缺口在 v1.9.4 装机版上**同样存在**（2026-12-04 用 `-Exe` 跑基线对照过），不是新引入的。

## 脚本

| 脚本 | 验什么 | 会不会改用户数据 |
|---|---|---|
| `settings-pages.ps1` | 设置窗口左侧菜单逐个点开（壁纸 / 场景 / 定时 / 插件 / Token 用量）不崩，日志无 ERROR | 否（不点保存） |
| `settings-actions.ps1` | 场景创建（空名校验）、定时添加（时间格式校验）两条弹窗路径 | 否（只触发校验，不保存） |
| `settings-shots.ps1` | 逐页截图（每个插件页 + 滚到底的第二张）→ `.pi/generated-shots/`，视觉整改后的人工目检用（docs/design/39） | 否 |
| `plugin-examples.ps1` | 设置页「插件」页的示例插件区 + 一键安装链路 | **会**（往 `%APPDATA%\ScreenMate\user-plugins\` 装示例插件） |

## 跑法

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\smoke\settings-pages.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\smoke\settings-actions.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\smoke\settings-shots.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\smoke\plugin-examples.ps1
```

`settings-actions.ps1` 会截图存到 `.pi/generated-smoke/`（截图是产物，不进 git）。

## 与其它验证的关系

- 纯逻辑（Core / Content / Plugins / 前端布局引擎）→ `dotnet test` + `node --test`，见 `tools/check.ps1`；
- 真实副屏（接管 / 光标 / 宿主窗口 / 热插拔）→ `tools/regression/real-screen-regression.ps1`；
- 托盘 / GDI → `tools/regression/tray-*.ps1`、`gdi-usage-watch.ps1`；
- 发布产物 → `tools/pack.ps1` 的打包自检。

> 新增界面冒烟时放这里，并在本文件登记一行 —— 别放 `.pi/`（那里不进版本库，清一次就没了）。
