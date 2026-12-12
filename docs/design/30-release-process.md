# 30 — 发版流程（打包 / tag / Release / 增量实测）

> 2026-12-03。承接 v1.9.0 / v1.9.1 两次发版。
> 2026-12-04 补：四步已脚本化成 `tools/release.ps1`（见文末「脚本化」），本文的坑与判据不变。
> 本文记的是**流程与坑**（不是功能）；功能变更见各自的版本文档。

## 结论

- **发版 = 四步，顺序不能乱**（现在一条命令：`tools/release.ps1 -Version X.Y.Z [-Publish]`）：
  1. **先写说明**（`docs\releases\release-notes-<版本>.md`，见下）→ 再提交 + 推 tag；
  2. `tools/pack.ps1 -Version X.Y.Z -ReleaseNotes <md>` 打包；
  3. `tools/publish_github_release.py --version X.Y.Z --notes <md> --assets ...` 建 Release + 传附件；
  4. **本机增量升级实测**（这是发版的验收条件，不是可选项）。
- **说明要入库**（2026-12-03 补）：发版说明写在 `docs\releases\release-notes-<版本>.md`，
  **不要只放 `.pi\`**（那里不进版本库，清一次就没了，GitHub Release 上的文字会成了唯一副本）。
  打包与建 Release 用的是**同一份**这个文件。
  2026-12-04 才发现 v1.3.0 / 1.3.2 / 1.4.0 / 1.5.0 / 1.5.1 / 1.6.0 / 1.7.0 的说明只存在于 `dist/`
  （gitignored）→ 已全部补进 `docs/releases/`。`release.ps1` 的 preflight 现在会查这个文件在不在。
- **说明是对外正式文本，发布前必审**（2026-12-12 立）：GitHub Release 与应用内「关于 → 更新说明」
  展示的就是它。五条文本标准（面向使用者 / 不甩术语 / 不留内部注记 / 不引仓库内部路径 /
  每条先说变化再说影响）见 [docs/releases/README.md](../releases/README.md)「文本标准」；
  内部技术细节只进 git 提交信息与 docs/。
- **最容易踩的坑：tag 推晚了** → Release 会变成 `untagged-xxxx` → **客户端按 URL 下载索引会 404，
  所有人都更新不到**。已在 v1.9.1 踩过（详见「坑 ①」）。
  `release.ps1` 强制「先 push tag 再建 Release」，并用 `--verify` 校验 `html_url` 是 `/releases/tag/vX.Y.Z`。
- **打包自检失败通常不是产物的问题**，是**正式实例占着单实例互斥体** → 产物启动即退（坑 ③）。
  `release.ps1` 的 preflight 会直接拦下。

## 一、四步流程

### ① 写说明 + 提交 + 推 tag

```bash
# 说明先写进版本库（docs\releases\release-notes-1.9.1.md）
git add -A && git commit -m "..."
git push origin main

git tag v1.9.1          # tag 打在**最终 commit** 上
git push origin v1.9.1  # ★ 必须在建 Release 之前推
```

> **tag 要打在「包含全部改动」的 commit 上**（v1.9.1 第一次打在版本号提交之前 → 远端 tag 指向旧 commit）。

### ② 打包

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\pack.ps1 `
  -Version 1.9.1 -ReleaseNotes docs\releases\release-notes-1.9.1.md
```

产出（`dist\vp\`）：

| 文件 | 用途 | 必须传 GitHub？ |
|---|---|---|
| `ScreenMate-X.Y.Z-win-x64-Setup.exe` | 安装器 | ✅ |
| `ScreenMate-X.Y.Z-win-x64-full.nupkg` | 全量包 | ✅ |
| `ScreenMate-X.Y.Z-win-x64-delta.nupkg` | 增量包 | ✅（索引里列了它） |
| `releases.win-x64.json` | 版本索引 | ✅ **缺一客户端就查不到新版本** |

依赖全局工具 `vpk`（`dotnet tool install -g vpk --version 1.2.161`，版本须与 Velopack 包一致）。

### ③ 建 Release + 传附件

```bash
PYTHONIOENCODING=utf-8 python tools/publish_github_release.py \
  --version 1.9.1 --notes docs/releases/release-notes-1.9.1.md \
  --assets dist/vp/ScreenMate-1.9.1-win-x64-Setup.exe \
           dist/vp/ScreenMate-1.9.1-win-x64-full.nupkg \
           dist/vp/ScreenMate-1.9.1-win-x64-delta.nupkg \
           dist/vp/releases.win-x64.json
```

- 凭据从 **git credential manager** 取，全程不落盘、不回显。
- 脚本**自带重试**（GitHub 连接时通时不通）。
- **重复执行是安全的**：同名 Release 会复用，已传的附件会 `[skip]`（v1.9.1 中断后靠这个补传成功）。

### ④ 本机增量升级实测（验收条件）

```powershell
& "$env:LOCALAPPDATA\ScreenMate\current\ScreenMate.App.exe" --update-now
```

**判据（缺一不可）**：

| 日志关键字 | 含义 |
|---|---|
| `Found 1 delta release(s) between X 和 Y` | 客户端找到了增量包 |
| `Applying 1 patches to ScreenMate-X-win-x64-full.nupkg` | **基包对上了**（对不上 → 退回 75MB 全量包） |
| `applying zsdiff patch: ...` | 逐文件打补丁（Velopack 的 delta 机制） |
| `Successfully applied 1 delta patches in Ns` | 增量组装成功 |
| `Found fast exit hook: --veloapp-updated` | 重启钩子正常 |
| `version.json` 变成新版本号 | 真的装上了 |

**实测值**：v1.9.0（1.8.3→1.9.0）、v1.9.1（1.9.0→1.9.1）均走增量，199~282KB。

## 二、坑（都真踩过）

### ① tag 推晚了 → Release 变成 untagged → 客户端更新不到

**现象**：删过远端 tag 再重推后，Release 的 `tag_name` 仍是 `v1.9.1`，但 `html_url` 变成
`.../releases/tag/untagged-cb5b5635...`；按 tag 查这个 Release **404**。
Velopack 的 `GithubSource` 按 release 的 tag/URL 找索引 → **索引 404 → 所有人都查不到新版本**。

**修法**：删掉这个 Release **重建**（附件重传即可，产物在本地 `dist\vp` 完好）。
重建时 tag 已存在且指向正确 commit → 自动绑定，URL 正确。

**教训**：
- **先推 tag，再建 Release**（顺序反了就会踩这个坑）。
- 恢复时用 `PATCH /releases/{id}` 改 `tag_name` **不够** —— GitHub 的 URL 缓存定型了，改不回来。

### ② 重打包会毁掉 delta 基包

增量包的 delta 是基于「上一版的 full nupkg」逐字节算出来的。base 包重打一次就变了 →
用户升级时 Velopack 认不出基包 → **放弃 delta、退回 75MB 全量包**。

**防护**：`docs\releases\published-hashes.json`（版本 → full nupkg 的 SHA256，**入库**）。
`pack.ps1` 重打时会比对，不一致直接报错；`release.ps1` 的 preflight 看到该版本已在表里就直接中止。

> 2026-12-04：哈希表原先放在 gitignored 的 `dist\vp\`，清一次 dist 或换机器 → 防护和 delta 基包一起没。
> 现在唯一来源是入库的那份（`dist\vp` 里若还留着旧副本，以入库的为准）。
> **基包本身仍只有 `dist\vp` 一份、没备份** —— 要不要挪到仓库外另存，属于待定事项。

> **不要用已发布过的版本号重跑 `pack.ps1`**。确实要重发该版本：先删掉 GitHub 上的旧 Release，
> 并同步更新 `published-hashes.json` 里的该版本记录。

### ③ 打包自检失败 → 通常是「正式实例在跑」

自检会启动 `dist\ScreenMate\ScreenMate.App.exe --takeover --diagnostics`，
等日志里出现「接管已启用 + 仪表盘自检」。**正式实例还在跑时，它占着单实例互斥体
（`Local\ScreenMate.SingleInstance`）→ 产物启动即退 → 自检结果为空**。

**做法**：冒烟前先停正式实例，验完再拉回来。
**收进程只按精确 PID**（`Stop-Process -Id <pid>`），**禁止 `taskkill //IM`** ——
按镜像名会把用户正在跑的正式实例一起杀掉（真机事故 2026-11-29）。

### ④ 打包目录被 WebView2 残留锁住

自检跑过之后，`dist\ScreenMate\ScreenMate.App.exe.WebView2\` 里留下 Crashpad 文件，
下次打包 `Remove-Item $out -Recurse -Force` 报「文件正被另一进程使用」。

**做法**：删掉那个残留目录再打包。
⚠️ **别乱杀 `msedgewebview2.exe`** —— 实测 16 个里可能一个都不是我们的
（Windows CBS、「闪电说」等别的应用也在用）。先按 `--user-data-dir` 确认归属再动手。

### ⑤ GitHub 网络时通时不通

`git push` 反复 `Connection reset` / `Failed to connect`；`python` 直连 GitHub 也偶发 401/404。
**所有 GitHub 操作都要带重试**（发布脚本内置了；`git push` 得自己包循环）。

```bash
for i in 1 2 3 4 5; do
  git push origin main && git ls-remote origin refs/heads/main | grep -q "$(git rev-parse HEAD)" && break
  sleep 12
done
```

### ⑥ 别用 `git push origin :refs/tags/X` 删远端 tag

删了再推同名 tag，**GitHub 不会把已有 Release 重新绑回新 tag** → 直接踩坑 ①。
要改 tag 就 `git tag -f` + `git push --force origin tag`，但那也**不会**重新绑定 Release ——
所以顺序必须是「先推 tag，再建 Release」。

### ⑦ 直接杀进程会残留光标裁剪

`Stop-Process`（或任务管理器结束进程）**不走优雅退出** → 应用来不及 `ClipCursor(NULL)` →
**裁剪矩形留在会话里**（实测残留 `0,0 - 2810,1800`，主屏是 2880 宽）→ 鼠标在右边缘被卡住。

**做法**：杀完实例后跑一次 `tools\emergency\release-cursor.ps1`（会解除裁剪 + 校验光标能到虚拟桌面远角）。
正常退出（托盘「退出」）不会有这个问题。

### ⑧ GitHub 网络不稳 → 增量升级实测会卡住

本机到 github.com 的 CDN 实测**时通时不通**：curl 3 次里挂 1 次（21s 超时），通的也要 16s。
Velopack 的 HTTP **没有超时** → 客户端可能卡在 `Retrieving latest release feed` **十几分钟不返回**。

**做法**：
- 增量实测卡住时**先看日志**（最后一行是 `Retrieving latest release feed` 就是网络卡住，不是代码问题），
  杀掉那个 PID 再跑一次（本机第二次即成，57s 走完 delta）；
- 预热连接（先 curl 一次 release 索引）成功率更高；
- 别把它误判成「发布坏了」——Release 本身已经校验通过（`--verify`）。

## 三、发版前的检查清单

- [ ] 版本号符合规则：**修 bug 只加第三位**（1.9.0→1.9.1）；**大功能才动第二位，且要用户点头**。
- [ ] `csproj` 的 `<Version>` 已改。
- [ ] 构建 + 单测 + 前端单测全过（`dotnet build` / `dotnet test` / `node --test "tests/frontend/*.test.mjs"`）。
- [ ] release notes 已写（**面向用户**，不是给开发看的）。
- [ ] **tag 已推**（且指向最终 commit）。
- [ ] 打包自检通过。
- [ ] Release 建好、URL 正确（`/releases/tag/vX.Y.Z`，**不是 untagged**）、四个附件都在。
- [ ] 远端索引 `releases.win-x64.json` 能下载，且含新版本的 Full + Delta 两条。
- [ ] **本机增量升级实测**通过（判据见上）。
- [ ] 升级后功能实测（本次：托盘提示内容、条形比例、插件通道）。
- [ ] `AGENTS.md` 的当前状态段更新为「已发布」。

## 四、收尾

- 测试用的示例插件要从 `%APPDATA%\ScreenMate\user-plugins\` 里清掉。
- 正式实例要拉回来（用户正在用的那个）。
- `git status` 干净，远端 main / tag / Release 三者一致。
- **`docs/releases/published-hashes.json` 的改动要提交并推送**（它是 delta 基包的防护）。

## 五、脚本化（2026-12-04）

四步 + 六个坑已经变成一条命令：

```powershell
# 只到打包为止（不 commit / 不 tag / 不 push），先看产物对不对
powershell -NoProfile -ExecutionPolicy Bypass -File tools\release.ps1 -Version 1.9.5 -PackOnly

# 完整发版（push 与建 Release 仍会交互确认；加 -Yes 则不再问）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\release.ps1 -Version 1.9.5 -Publish
```

preflight 拦下的（都是踩过的坑）：

| 检查 | 对应坑 |
|---|---|
| 版本号是 `x.y.z`（不带 `-dev`）、说明文件存在 | 说明要入库 |
| 版本号不在 `published-hashes.json` 里 | 坑②：重打毁 delta 基包 |
| 工作区干净、分支是 main、远端没有同名 tag | 坑①：tag 要打在最终 commit 上 |
| 没有 ScreenMate 实例在跑 | 坑③：正式实例占互斥体 → 产物自检为空 |

`--verify`（`publish_github_release.py`）校验两件：`html_url` 含 `/releases/tag/vX.Y.Z`
（不是 `untagged-…`，坑①）、三件套附件齐全。

> **push 与建 Release 命中红线**：脚本默认会停下来问「输入 yes 继续」，
> 只有你显式加 `-Yes` 才会直接执行。

## 相关文档

- v1.9.0 的功能与排版：`docs/design/29-tray-tooltip-fallback.md`
- 自更新链路：`docs/design/11-auto-update.md`
- 版本号规则：AGENTS.md「发布边界」
- 发版流程（打包 / tag / Release / 增量实测）与必踩的坑：`docs/design/30-release-process.md`
