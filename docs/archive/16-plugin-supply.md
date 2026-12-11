# 16 插件供给侧闭环（示例插件 + 打包工具 + 插件目录）

> 状态：**部分退役（2026-12-11）** —— 用户决定「示例插件功能不需要」，随包示例插件整体删除：
> `examples/` 目录、`PluginService.ListExamples` / `InstallExample`、设置页「插件」页的「示例插件」区、
> `AppPaths.ExamplesPluginsRoot` 与打包时的 `examples/**` 输出全部移除。
> **仍然有效的部分**：① 插件打包工具 `tools/package-plugin.ps1`；② 插件模板 `templates/plugin-template`；
> ③ 插件目录文档 `docs/plugin-catalog.md`；④ 内置 id 是保留 id 的约束（用户插件不能顶掉内置插件）。

## 1. 问题

现状（2026-11-29）：

- 写插件：模板 + API 文档齐全，**能做**；
- 打包：只能手打 zip（结构要求：manifest.json 在包根），**麻烦**；
- 拿插件：除了随包的 7 个内置插件，**没有任何地方能拿到别人的插件**；
- 装插件：能导入 zip / 目录，**能用**。

于是整条链断在「供给」：用户装完 ScreenMate，副屏上只有内置的那几个；
会写插件的人写完之后没有分发路径，写了等于只给自己用。

这轮的三件事正好补上这段：**示例随包（普通人也有东西可装）→ 打包工具（作者能产出包）→ 目录文档（包有地方能找到）**。

## 2. 目录与命名约定

```
examples/                       # 示例插件（随包输出到程序目录 examples\）
└── plugins/
    ├── focus-timer/            # 番茄钟：计时 + 交互 + 设置持久化
    │   ├── manifest.json       # 必须
    │   ├── index.js            # 必须（manifest.entry 指向它）
    │   ├── style.css           # 可选（manifest.style）
    │   └── README.md           # 可选：这段代码在演示什么、怎么改
    ├── quick-note/             # 速记：副屏上写一句话并持久显示
    └── daily-quote/            # 每日一句：net.fetch + 本地缓存 + 优雅降级
```

- 示例插件 id 用小写字母 + 短横线，与内置插件不重名（内置 id 是保留 id，见 design/15）；
- 示例插件**不在 `plugins/`（内置目录）**——内置插件随包直接生效、不可卸载；
  示例插件要走「用户插件」路径：装到 `%APPDATA%\ScreenMate\user-plugins\<id>\`，**可卸载**。

## 3. 安全边界

| 面 | 结论 |
|---|---|
| 示例插件的信任级别 | 与内置插件同级（**随包内容**，发布时人工审过）；但它只能通过宿主安装器安装，不自动生效 |
| 安装路径 | 复用 `PluginInstaller.InstallFromDirectory`（同一套校验：manifest 合法性、id 字符集、入口文件存在、路径穿越防护、体积/文件数上限） |
| id 冲突 | `PluginInstaller` 的保留 id 机制拦着：示例 id 不得与内置 id 相同，也不得与已安装用户插件相同 |
| 网络 | 只有 `daily-quote` 声明 `net` 权限，走宿主 `NetProxy`（禁内网、手动跟随重定向、每跳重校验、体积上限） |
| 密钥 | 示例插件**不需要任何密钥**——这是刻意约束：示例要能「装完就能用」 |
| 远程代码 | **本轮不引入**。示例是随包的固定内容，不从网络下载任何插件 |

## 4. 宿主侧改动

1. **随包输出**：`ScreenMate.App.csproj` 增加 `examples/**` → 程序目录 `examples\`；
2. **路径**：`AppPaths.ExamplesPluginsRoot` = 程序目录 `examples\plugins`；
3. **服务**：`PluginService` 增加
   - `ListExamples()`：读示例目录，解析 manifest，返回「id / name / icon / description / version / 是否已安装」；
   - `InstallExample(id)`：走 `PluginInstaller.InstallFromDirectory`（示例目录 → 用户插件目录），复用 `AfterInstall`（写顺序 + 重写清单 + 重载仪表盘）；
4. **界面**：设置页「插件」页底部加「示例插件」区——列出未安装的示例，每个一个「安装」按钮。

约定：`PluginService` 不知道 WPF，也不自己弹窗；界面只负责显示列表与调用安装。

## 5. 打包工具（给插件作者）

`tools/package-plugin.ps1 -Path <插件目录> [-OutDir <输出目录>]`

- 校验：目录里有 manifest.json；id 合法（`^[a-z0-9][a-z0-9._-]{0,63}$`）；`apiVersion` = 1；`entry` 文件存在；
- 排除：`.git`、`node_modules`、`*.tmp`、`Thumbs.db`、隐藏文件；
- 产出：`<id>-<version>.zip`，**manifest.json 在包根**（与 `PluginInstaller` 的期望一致）；
- 默认输出到 `dist\plugins\`。

## 6. 插件目录（文档）

`docs/plugin-catalog.md`：现成插件清单（内置 7 个 + 示例 3 个）+ 各自的用途 + 安装方式 +
「如何发布自己的插件」三步（写 → 打包 → 发 zip）。

## 7. 验证

- 单测：`PluginService` 的示例安装链路（列出示例 → 安装 → 已安装标记 → 装完进插件列表）；
- 构建 + 全量测试；
- 打包自检（`tools/pack.ps1`）确认 `examples\` 进了发布目录；
- 设置页冒烟：插件页能看到示例区并装上一个（不抢前台的方式）。

## 8. 下一轮（不在本轮范围）

- **远程安装**：宿主新增「从 URL 安装插件」的能力（下载走 `NetProxy` + 校验 + 安装），
  配一个内置的「插件目录」插件拉索引 JSON → 这才是真正的「点一下就装」；
  前提是先设计清楚「远程代码安装」的安全边界（索引来源可信度、签名、版本锁定）。
- 插件签名校验、插件依赖与版本更新。

## 9. 落地记录（2026-11-29）

### 做了什么

| 内容 | 位置 |
|---|---|
| 三个示例插件（番茄钟 / 速记 / 每日一句，各带 README 讲清楚演示了什么） | `examples/plugins/` |
| 随包输出到程序目录 `examples\plugins\` | `ScreenMate.App.csproj` |
| 示例目录路径 | `AppPaths.ExamplesPluginsRoot` |
| 示例清单 + 一键安装（复用 `PluginInstaller`，含保留 id 拦截） | `PluginService.ListExamples()` / `InstallExample()` |
| 设置页「插件」页底部的「示例插件」区 | `App/Settings/PluginsPage.xaml(.cs)` |
| 打包工具（校验 id / apiVersion / 入口文件，排除开发杂物） | `tools/package-plugin.ps1` |
| 插件目录页（现成插件清单 + 三种安装方式 + 如何发布自己的） | `docs/plugin-catalog.md` |

### 验证

- 单测：新增 `PluginExampleTests` 10 项（列出示例 / manifest 坏掉跳过 / 安装后出现在插件列表 /
  安装后标记为已安装 / 不存在与非法 id 拒绝 / 与内置 id 同名被拦）→ **329 项全过**；
- 打包：`pack.ps1 -Version 1.3.4 -SkipSmoke` → 发布目录含 `examples\plugins\{daily-quote,focus-timer,quick-note}`
  （验证后已清理 1.3.4 的未发布产物与 `published-hashes.json` 记录，避免污染「已发布」清单）；
- 打包工具：对 `examples/plugins/focus-timer` 打包成功 → `dist/plugins/focus-timer-1.0.0.zip`
  （3.6 KB，4 个文件，`manifest.json` 在包根）；
- UI 冒烟（只用 UI Automation，不模拟键鼠）：设置 → 插件 → 示例区出现 3 个「安装」按钮 →
  点安装后示例插件进入 `%APPDATA%\ScreenMate\user-plugins\` → 清理恢复 → 日志无 ERROR/异常。

### 坑

- **PowerShell 5.1 解析不了 `[string]$OutDir = '',` 后跟逗号的参数写法**（报 MissingExpressionAfterToken）：
  默认值改成在 param 之后用 `if (-not $OutDir)` 设置。
- `System.IO.Compression.ZipArchiveMode` 在 `System.IO.Compression` 程序集里，
  只加载 `System.IO.Compression.FileSystem` 会报「找不到类型」。
- PowerShell 脚本文件必须存 **UTF-8 with BOM**，否则中文注释/字符串按 GBK 读会报解析错误。

