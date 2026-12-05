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

## 本目录还有什么

| 文件 | 用途 |
|---|---|
| `release-notes-<版本>.md` | 用户向发版说明（打包与建 Release 用同一份） |
| [published-hashes.json](published-hashes.json) | **已发布版本的 full nupkg SHA256**（`tools/pack.ps1` 读它，防止重打覆盖 delta 基包）。必须入库：它原先在 gitignored 的 `dist/vp/` 里，清一次 dist 防护就没了 |

> 2026-12-04 补档：v1.3.0 / v1.3.2 / v1.4.0 / v1.5.0 / v1.5.1 / v1.6.0 / v1.7.0 的说明原先只存在于
> `dist/`（gitignored），已挪进本目录 —— 那是它们唯一的副本。

| 版本 | 说明 |
|---|---|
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
