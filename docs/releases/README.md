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

| 版本 | 说明 |
|---|---|
| v1.9.2 | [release-notes-1.9.2.md](release-notes-1.9.2.md) |
| v1.9.1 | [release-notes-1.9.1.md](release-notes-1.9.1.md) |
| v1.9.0 | [release-notes-1.9.0.md](release-notes-1.9.0.md) |
| v1.8.2 | [release-notes-1.8.2.md](release-notes-1.8.2.md) |
| v1.8.0 | [release-notes-1.8.0.md](release-notes-1.8.0.md) |
| v1.3.3 | [release-notes-1.3.3.md](release-notes-1.3.3.md) |
| v1.2.0 | [release-notes-1.2.0.md](release-notes-1.2.0.md)（[GitHub 版](release-notes-1.2.0-github.md)） |
