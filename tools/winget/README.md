# winget 清单（准备提交到 microsoft/winget-pkgs）

本目录保存 ScreenMate 提交到 [winget-pkgs](https://github.com/microsoft/winget-pkgs) 的清单源文件，
路径结构与上游一致：`manifests/<首字母>/<Publisher>/<Package>/<版本>/`。

当前已备好的版本目录：`manifests/y/Yumees/ScreenMate/` 下的 `1.0.0/`、`1.1.0/`、`1.2.0/`
（**1.2.0 已提 PR**：https://github.com/microsoft/winget-pkgs/pull/491687 ，等待维护者审核；
`1.0.0/` 与 `1.1.0/` 是历史留存——它们从未真正提交到 winget，PR 里只放最新的 `1.2.0/`）。

| 文件 | 作用 |
|---|---|
| `Yumees.ScreenMate.yaml` | 版本清单（声明版本号与默认语言） |
| `Yumees.ScreenMate.installer.yaml` | 安装器清单（下载地址、SHA256、ARP 匹配信息） |
| `Yumees.ScreenMate.locale.en-US.yaml` | 英文语言清单（defaultLocale） |
| `Yumees.ScreenMate.locale.zh-CN.yaml` | 中文语言清单 |

## 发新版本时要改什么

1. `tools/pack.ps1 -Version x.y.z` 重新打包，拿到 `dist\vp\ScreenMate-x.y.z-win-x64-Setup.exe`
   （脚本会校验它与 vpk 刚写出的安装包一致，避免误传历史版本）
2. 算它的 SHA256，填进 installer.yaml 的 `InstallerSha256`
3. 复制上一个版本目录为 `x.y.z/`，改：
   - `PackageVersion: x.y.z`
   - `ReleaseDate: <发布日期>`
   - `InstallerUrl` 里的 tag 换成 `vX.Y.Z`，文件名用**带版本号**的那个
   - `Yumees.ScreenMate.yaml` 里的 `DefaultLocale` 保持 `en-US`
4. 在 winget-pkgs 上提 PR，同时把旧版本目录删掉（默认版本只保留最新的那个版本目录）

## 提交步骤（winget-pkgs 是 PR 制，不接受直接推送）

已有脚本：`python tools/submit_winget_manifest.py --version 1.2.0`
（走 GitHub API：fork → 建分支 → contents API 写清单 → 建 PR，不用克隆那个大仓库；
凭据取自 git credential manager，不落盘）。下面是手工流程：

1. Fork `microsoft/winget-pkgs` 到自己账号
2. 在 fork 里新建分支，例如 `packages/yumees-screenmate-1.2.0`
3. 把本目录 `manifests/y/Yumees/ScreenMate/<版本>/` 下的 4 个文件复制到 fork 的同名路径
   （即 `manifests/y/Yumees/ScreenMate/<版本>/`）
4. 提 PR 到 `microsoft/winget-pkgs` 的 `master` 分支，PR 标题用 `New package: Yumees.ScreenMate (1.2.0)`
5. 等 CI 自动校验（会跑 lint + 校验 SHA256 与下载地址），通过后一般 1–3 个工作日合并
6. 合并后用户即可 `winget install Yumees.ScreenMate`

## 校验

本地装了 winget 的话可以先粗查：

```powershell
winget search ScreenMate        # 合并后才会搜到
```

提交前建议用官方校验工具：
<https://github.com/microsoft/winget-cli/tree/master/Promote>（或 `wingetcreate` / `winget lint` 的在线版）。
