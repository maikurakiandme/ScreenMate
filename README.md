# ScreenMate

Windows 常驻托盘小工具：**外接显示器时，让其他软件都以为你只有一块屏幕，同时把副屏变成一块专用屏。**

![副屏仪表盘](docs/images/dashboard-secondary.png)

- **单屏假象**：鼠标被锁在主屏，窗口不会跑到副屏——游戏、剪辑、多窗口工作都不被打断。
- **副屏不闲置**：副屏显示你的插件面板、动态壁纸，或者把某个应用「搬」过去盯着。

---

## 快速开始

1. 从 [Releases 页面](https://github.com/maikurakiandme/ScreenMate/releases) 下载 `ScreenMate-*-win-x64-Setup.exe`，双击安装
   （装到 `%LOCALAPPDATA%\ScreenMate\`，不需要管理员权限）。装好后就能用应用内「检查更新」自动升级，不用再手动下载。
2. 从开始菜单（或桌面快捷方式）启动 ScreenMate。托盘出现一个图标，右键能看到全部功能。
3. **左键单击托盘图标** = 接管模式 ⇄ 正常模式。

> 需要 Windows 10/11；.NET 运行时已内置，无需另装。
> 副屏内容需要 **Microsoft Edge WebView2 运行时**（Win10/11 一般自带；缺失时会弹窗提示并给下载链接）。
>
> **Windows 提示「已保护你的电脑」？** 安装包未做代码签名，这是正常现象：点「更多信息」→「仍要运行」即可。

---

## 怎么用

### 托盘图标

| 操作 | 效果 |
|---|---|
| 左键单击 | 切换接管 / 正常模式 |
| 右键 | 接管模式、编辑副屏布局、重新加载、导入插件、设置、场景、打开日志目录、退出 |
| 悬停 | 显示**托盘提示**（系统 tooltip）：内置的 Token 用量、以及任何插件推送过来的内容 |

图标长什么样代表当前状态：**空心主屏 = 正常模式，实心高亮主屏 = 接管模式**（接管中鼠标被锁在主屏）。

托盘提示的排版、预算、显示顺序都由程序统一处理，插件只提供内容——
所以任何插件都能往这里放自己的信息，详见[插件目录](docs/plugin-catalog.md#往托盘里放信息traypublish)。

> 托盘提示是**系统 tooltip**：图标折叠进任务栏「^」溢出区时**照样会显示**（弹开溢出区再悬停即可）。

### 接管模式

- 鼠标被裁剪在主屏内，越界拉回来——副屏方向甩鼠标也不会「丢」；
- 跑到副屏上的窗口会被自动搬回主屏；
- **紧急恢复**：任何情况下按 `Ctrl + Alt + M` 强制回到正常模式（鼠标被别的程序抢走时用）。

> **主屏边缘为什么「差一点点」够不到？**
> 为了保证光标图像也绝不会画到副屏上，与副屏相邻的那条主屏边缘会内缩一个光标宽度
> （100% 缩放 32px、200% 缩放 64px）。这是「不漏光标」的代价，其余边缘不受影响。

### 操作副屏（过界手势）

副屏默认是「只看不动」的。需要点副屏上的东西时：

1. **按住 `Alt`** → 光标解锁，可以移到副屏上；
2. 在副屏上操作（点插件、滚网页壁纸）；
3. **松开 `Alt`** → 光标立刻裁回主屏。

> 鼠标还按着的时候松开 `Alt` 不会立刻裁回——等你松开鼠标才裁，避免那一下点击误触到主屏上的窗口。
> 网页壁纸里的链接：副屏上按住 `Alt` 点击不会触发下载（已屏蔽）。

### 副屏布局（拖动卡片）

副屏上的卡片位置、尺寸都可以自己摆：

1. 托盘右键 →「编辑副屏布局…」；
2. 光标自动解锁，直接在副屏上**拖动卡片**改位置，拖**右下角手柄**改大小；
3. 副屏底部有「保存布局 / 取消 / 重置为网格」；
4. 保存后一直生效（换分辨率也按比例还原）。

也可以从设置 →「显示与布局」→「开启布局编辑…」进入同一模式。

**排布辅助（网格 + 吸附）**：编辑模式下背景有网格底纹（可切稀/标/密三档），
拖动和缩放会自动吸附到网格线、其它卡片的边缘/中心、屏幕边缘/中心，
还会在卡片间距相等时自动吸附（显示「80 = 80」提示）；命中时画品红参考线，一眼看到贴的是哪条。

- 按住 **Shift 拖动** = 临时不吸附；工具条「🧲 吸附」是总开关，「▦ 网格」控制底纹显隐；
- **多选**：Ctrl/Shift+点击卡片加选，选中多张后拖任意一张整组移动，工具条出现**对齐/等宽/等距分布**按钮；
- **微调**：方向键 1px、Shift+方向键 10px、Ctrl+方向键一格网格；单选时工具条显示 X/Y/宽/高数值框，输入回车生效；
- **撤销/重做**：Ctrl+Z / Ctrl+Shift+Z（或工具条 ↩/↪）。

### 副屏放什么

| 内容 | 怎么设置 |
|---|---|
| 插件面板 | 内置时钟、月历、倒数日、待办、系统监控、天气、**Token 用量**；可启用/停用、排序 |
| 图片壁纸 | 设置 → 壁纸：选单张图片或文件夹（按间隔轮播） |
| 视频壁纸 | 选 mp4/webm/m4v 文件（系统硬解，实测 2560×1080 满 30fps） |
| 网页壁纸 | 填 http(s) 地址或本地 html（站点禁止嵌入时会空白） |
| 某个应用窗口 | 设置 → 副屏：捕获当前窗口，托管到副屏指定区域（整屏/半屏） |

### 插件

- **装自己的插件**：设置 → 插件 →「打开模板目录」，照着模板改；或直接导入别人给的 zip。
- **现成插件**：见 [插件目录](docs/plugin-catalog.md)（内置 7 个 + 示例 3 个 + 如何发布自己的）。
- **示例插件**：随程序附带三个（番茄钟 / 速记 / 每日一句），设置 → 插件 → 底部「示例插件」区点「安装」即可。
- **管理**：导入 zip / 从目录安装、启用停用、卸载、排序。
- **每个插件一个独立设置页**：设置左侧菜单 →「插件」→ 选中某个插件，
  它的参数、密钥、位置都在自己的页里（图标 + 名称 + id + 版本 + 说明，一眼分得清）。
- 插件设置存放在 `%APPDATA%\ScreenMate\plugin-settings\`，插件本体在 `%APPDATA%\ScreenMate\user-plugins\`。

### Token 用量（MiniMax / 小米 MiMo）

内置插件，看你的 AI 编程套餐（M Plan / Token Plan）还剩多少额度：

- 设置 → 插件 → **Token 用量** → 填 MiniMax 订阅 Key 与 MiMo Token Plan Key（各点「打开控制台」去复制）；- 副屏上分块显示两家用量：MiniMax 看 5 小时窗口与周窗口，MiMo 看本月 Credits 余量，
  带重置倒计时，剩余不足 10% 会亮「⚠ 额度将尽」；
- **Key 不会被插件拿到**：由 ScreenMate 用 Windows DPAPI 加密存在本机（`%APPDATA%\ScreenMate\secrets\`），
  只有查询结果会交给插件显示；日志里也不记录 Key。
- **Key 只在白名单接口上使用**：带 Key 的请求只能发往插件自己声明的 URL 前缀（如用量查询接口），
  并有频率上限（30 次 / 10 分钟）；插件请求内网地址或跳转到内网会被直接拒绝。
- 区域要选对（MiniMax 国内/国际、MiMo 中国/新加坡），选错会提示 Key 无效。

### 场景（内容编排）

把「显示哪些插件 + 顺序 + 壁纸 + 列数」存成场景（工作 / 休息 / 专注…）：

- 托盘右键 →「场景」→ 一键切换；
- 设置 →「场景」：从当前设置创建、更新、重命名、删除；
- 设置 →「定时」：到点自动切换（可按星期）；手动切换过的场景，在下个定时点前不会被抢回。

### 开机自启

设置 → 常规 → 开机自启（写当前用户的启动项，不装服务、不改系统配置）。

### 设置窗口怎么用

左侧是分类菜单（常规 / 副屏 / 显示与布局 / 壁纸 / 插件 / 场景 / 定时 / 关于），
右侧是当前页面的内容；「插件」下面每个插件一个子项，点进去就是那个插件自己的设置页。
改完点右下角「保存」生效。

### 检查更新

设置 →「关于」→「检查更新」。有新版本时会显示版本号和更新日志，点「下载并重启」即可完成升级。

- 更新走 GitHub Releases，只在你**手动点击**时才会联网，不会后台悄悄下载；
- 采用差分包，小版本通常只下载几百 KB；
- 你的设置、插件、数据都在 `%APPDATA%\ScreenMate\`，升级不会丢。

### 鼠标被别的程序抢走

如果接管中光标不听话（其他软件也在裁剪鼠标），ScreenMate 会自动抢回来，并在托盘弹一次提示；
紧急恢复热键 `Ctrl + Alt + M` 任何时候都有效。

---

## 常见问题

**副屏没反应 / 全黑？**
确认副屏在系统里是「扩展」而不是「复制」模式；拔插线缆后应自动恢复接管，否则重启 ScreenMate。

**副屏是黑的但有声音？**
副屏内容依赖 WebView2 运行时。托盘右键 →「打开日志目录」，看最新日志有没有相关报错。

**鼠标卡在主屏边缘出不来？**
按 `Ctrl + Alt + M`。

**窗口老是被搬回主屏？**
这是「单屏假象」的正常行为。要让某个窗口留在副屏，在设置里把它设为托管应用。

**日志在哪？**
托盘右键 →「打开日志目录」（`%APPDATA%\ScreenMate\logs\`）。

**怎么卸载？**
关掉 ScreenMate，在 Windows「设置 → 应用 → 已安装的应用」里卸载 ScreenMate 即可（程序目录 `%LOCALAPPDATA%\ScreenMate\`）。
设置和插件在 `%APPDATA%\ScreenMate\`，需要时一并删除。

---

## 开发者

**一条命令跑完全部验证**（本地与 CI 走同一条路径）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\check.ps1
# → 编译（Release）→ .NET 单测 → 格式检查 → 前端单测 → Markdown 链接检查
```

分步来也行：

```
构建：dotnet build ScreenMate.slnx
测试：dotnet test
      node --test "tests/frontend/*.test.mjs"   # 布局引擎单测（吸附/对齐/撤销）
格式：dotnet format ScreenMate.slnx --verify-no-changes   # 门禁：CI 也会跑这条
打包：powershell -ExecutionPolicy Bypass -File tools\pack.ps1 -Version 1.0.0
      → dist\ScreenMate\（发布目录）+ dist\vp\（安装包 / 更新包 / 版本索引）
```

打包需要全局工具 `vpk`（版本需与 Velopack 包一致）：`dotnet tool install -g vpk --version 1.2.161`。

写插件看 [插件 API v1](docs/design/02-plugin-api-v1.md)；
更新相关的设计见 [docs/design/11-auto-update.md](docs/design/11-auto-update.md)。

没有外接屏时用内置模拟模式开发：`ScreenMate.App.exe --dev-sim`（模拟一块副屏，容器窗口化预览）、
`--dev-preview`（只开仪表盘预览）。有外接屏时用真机回归脚本：

```powershell
powershell -ExecutionPolicy Bypass -File tools\regression\real-screen-regression.ps1 -Phase basic|hosted|zorder|interact
```

界面改动还要跑界面冒烟（需本机真实桌面）：`tools\smoke\*.ps1`，说明见 [tools/smoke/README.md](tools/smoke/README.md)。

文档索引：

- **[docs/README.md 文档总索引](docs/README.md)**（每篇文档的状态列都在那里）
- [更新日志 CHANGELOG.md](CHANGELOG.md)（已发布版本的变更）
- [架构与实现进度](docs/design/01-v1-architecture.md)
- [插件 API v1](docs/design/02-plugin-api-v1.md)
- [插件目录（现成插件 + 如何发布自己的）](docs/plugin-catalog.md)
- [自动更新（Velopack + GitHub Releases）](docs/design/11-auto-update.md)
- [接管健壮性（混合 DPI / 裁剪自检 / z 序守护）](docs/design/10-takeover-robustness.md)
- [真机回归记录](docs/research/05-real-screen-regression.md)
- [调研笔记目录](docs/research/00-research-backlog.md)

技术路线：兼容模式（光标裁剪 + 窗口守卫 + 置顶容器）。原计划的「专业模式」（Windows Specialized Display + 自定义合成器）
已随「只支持一块外屏」的产品决策作废。调研历史见 [docs/research/01-single-screen-illusion.md](docs/research/01-single-screen-illusion.md)。
