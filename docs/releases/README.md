# 发版说明存档

> 每次发版的**用户向说明**（GitHub Release 上显示的就是这一份）存档在这里。
>
> **为什么要入库**：这些说明原先只存在于 `.pi/`（gitignored），`.pi` 一清就没了 ——
> GitHub Release 上的文字成了唯一副本，改不动、检索不到、也没法重发。
>
> **约定**：发版时把说明写成 `release-notes-<版本>.md` 放进本目录，
> 再用同一份文件喂给 `tools/pack.ps1 -ReleaseNotes` 与 `tools/publish_github_release.py --notes`。
>
> 与 [CHANGELOG.md](../../CHANGELOG.md) 的分工：
> - **CHANGELOG.md**：全部版本的**简明**变更记录（每个版本都有）；
> - **本目录**：有完整用户向说明的版本（讲清「为什么」「对用户有什么影响」）。
>   没有独立说明的版本只出现在 CHANGELOG 里。

## 文本标准（2026-12-12 立，发布前必审）

发版说明与 CHANGELOG 的版本条目是**对外正式文本**：GitHub Release 页面和应用内
「关于 → 更新说明」展示的就是它，按「能不能直接给用户看」审核，不是写给开发者的笔记。

1. **面向使用者**：说「你得到了什么 / 什么变好了」，不写开发过程；
2. **用词平实**：不甩内部术语（单元测试、门禁、check.ps1、冒烟、实测、delta、token、文档编号…）；
3. **不留内部注记**：「（用户要求）」「（用户实测）」「带单测」这类过程标记一律不出现；
4. **不引用仓库内部**：文件名、路径、`docs/design/xx` 不进正文；
5. **每条一两句**：先说变化，再说对用户的影响 / 怎么用；分组用「新增 / 修复 / 调整」。

内部技术细节的去处：**git 提交信息与 `docs/`**。发布前把全文过一遍：
「这段直接贴给用户看，行不行？」—— 不行就改到行为止。

## 本目录还有什么

| 文件 | 用途 |
|---|---|
| `release-notes-<版本>.md` | 用户向发版说明（打包与建 Release 用同一份） |
| [published-hashes.json](published-hashes.json) | **已发布版本的 full nupkg SHA256**（`tools/pack.ps1` 读它，防止重打覆盖 delta 基包）。必须入库：它原先在 gitignored 的 `dist/vp/` 里，清一次 dist 防护就没了 |

> 2026-12-04 补档：v1.3.0 / v1.3.2 / v1.4.0 / v1.5.0 / v1.5.1 / v1.6.0 / v1.7.0 的说明原先只存在于
> `dist/`（gitignored），已挪进本目录 —— 那是它们唯一的副本。

| 版本 | 说明 |
|---|---|
| v1.29.3 | [release-notes-1.29.3.md](release-notes-1.29.3.md) |
| v1.29.2 | [release-notes-1.29.2.md](release-notes-1.29.2.md) |
| v1.29.1 | [release-notes-1.29.1.md](release-notes-1.29.1.md) |
| v1.29.0 | [release-notes-1.29.0.md](release-notes-1.29.0.md) |
| v1.28.0 | [release-notes-1.28.0.md](release-notes-1.28.0.md) |
| v1.27.1 | [release-notes-1.27.1.md](release-notes-1.27.1.md) |
| v1.27.0 | [release-notes-1.27.0.md](release-notes-1.27.0.md) |
| v1.26.0 | [release-notes-1.26.0.md](release-notes-1.26.0.md) |
| v1.25.0 | [release-notes-1.25.0.md](release-notes-1.25.0.md) |
| v1.24.0 | [release-notes-1.24.0.md](release-notes-1.24.0.md) |
| v1.23.5 | [release-notes-1.23.5.md](release-notes-1.23.5.md) |
| v1.23.4 | [release-notes-1.23.4.md](release-notes-1.23.4.md) |
| v1.23.3 | [release-notes-1.23.3.md](release-notes-1.23.3.md) |
| v1.23.2 | [release-notes-1.23.2.md](release-notes-1.23.2.md) |
| v1.23.1 | [release-notes-1.23.1.md](release-notes-1.23.1.md) |
| v1.23.0 | [release-notes-1.23.0.md](release-notes-1.23.0.md) |
| v1.22.3 | [release-notes-1.22.3.md](release-notes-1.22.3.md) |
| v1.22.2 | [release-notes-1.22.2.md](release-notes-1.22.2.md) |
| v1.22.1 | [release-notes-1.22.1.md](release-notes-1.22.1.md) |
| v1.22.0 | [release-notes-1.22.0.md](release-notes-1.22.0.md) |
| v1.21.3 | [release-notes-1.21.3.md](release-notes-1.21.3.md) |
| v1.21.2 | [release-notes-1.21.2.md](release-notes-1.21.2.md) |
| v1.21.1 | [release-notes-1.21.1.md](release-notes-1.21.1.md) |
| v1.21.0 | [release-notes-1.21.0.md](release-notes-1.21.0.md) |
| v1.20.0 | [release-notes-1.20.0.md](release-notes-1.20.0.md) |
| v1.19.1 | [release-notes-1.19.1.md](release-notes-1.19.1.md) |
| v1.19.0 | [release-notes-1.19.0.md](release-notes-1.19.0.md) |
| v1.18.2 | [release-notes-1.18.2.md](release-notes-1.18.2.md) |
| v1.18.1 | [release-notes-1.18.1.md](release-notes-1.18.1.md) |
| v1.18.0 | [release-notes-1.18.0.md](release-notes-1.18.0.md) |
| v1.17.1 | [release-notes-1.17.1.md](release-notes-1.17.1.md) |
| v1.17.0 | [release-notes-1.17.0.md](release-notes-1.17.0.md) |
| v1.16.1 | [release-notes-1.16.1.md](release-notes-1.16.1.md) |
| v1.16.0 | [release-notes-1.16.0.md](release-notes-1.16.0.md) |
| v1.15.2 | [release-notes-1.15.2.md](release-notes-1.15.2.md) |
| v1.15.1 | [release-notes-1.15.1.md](release-notes-1.15.1.md) |
| v1.15.0 | [release-notes-1.15.0.md](release-notes-1.15.0.md) |
| v1.14.3 | [release-notes-1.14.3.md](release-notes-1.14.3.md) |
| v1.14.2 | [release-notes-1.14.2.md](release-notes-1.14.2.md) |
| v1.14.1 | [release-notes-1.14.1.md](release-notes-1.14.1.md) |
| v1.14.0 | [release-notes-1.14.0.md](release-notes-1.14.0.md) |
| v1.13.0 | [release-notes-1.13.0.md](release-notes-1.13.0.md) |
| v1.12.0 | [release-notes-1.12.0.md](release-notes-1.12.0.md) |
| v1.11.0 | [release-notes-1.11.0.md](release-notes-1.11.0.md) |
| v1.10.1 | [release-notes-1.10.1.md](release-notes-1.10.1.md) |
| v1.10.0 | [release-notes-1.10.0.md](release-notes-1.10.0.md) |
| v1.9.6 | [release-notes-1.9.6.md](release-notes-1.9.6.md) |
| v1.9.5 | [release-notes-1.9.5.md](release-notes-1.9.5.md) |
| v1.9.4 | [release-notes-1.9.4.md](release-notes-1.9.4.md) |
| v1.9.3 | [release-notes-1.9.3.md](release-notes-1.9.3.md) |
| v1.9.2 | [release-notes-1.9.2.md](release-notes-1.9.2.md) |
| v1.9.1 | [release-notes-1.9.1.md](release-notes-1.9.1.md) |
| v1.9.0 | [release-notes-1.9.0.md](release-notes-1.9.0.md) |
| v1.8.2 | [release-notes-1.8.2.md](release-notes-1.8.2.md) |
| v1.8.0 | [release-notes-1.8.0.md](release-notes-1.8.0.md) |
| v1.7.0 | [release-notes-1.7.0.md](release-notes-1.7.0.md) |
| v1.6.0 | [release-notes-1.6.0.md](release-notes-1.6.0.md) |
| v1.5.1 | [release-notes-1.5.1.md](release-notes-1.5.1.md) |
| v1.5.0 | [release-notes-1.5.0.md](release-notes-1.5.0.md) |
| v1.4.0 | [release-notes-1.4.0.md](release-notes-1.4.0.md) |
| v1.3.3 | [release-notes-1.3.3.md](release-notes-1.3.3.md) |
| v1.3.2 | [release-notes-1.3.2.md](release-notes-1.3.2.md) |
| v1.3.0 | [release-notes-1.3.0.md](release-notes-1.3.0.md) |
| v1.2.0 | [release-notes-1.2.0.md](release-notes-1.2.0.md)（[GitHub 版](release-notes-1.2.0-github.md)） |
