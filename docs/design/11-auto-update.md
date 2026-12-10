# 11 · 自动更新（Velopack + GitHub Releases）

> 结论先行：采用 **Velopack**（.NET 桌面应用的事实标准更新框架）做应用内更新，**GitHub Releases 作为唯一发布载体**，**per-user 安装**（`%LOCALAPPDATA%\Programs\ScreenMate`，免管理员），**只在用户手动点击「检查更新」时**联网查询。首个版本只发 full 包；delta 差分包从第二个版本起再启用。

## 已确认决策

| 项 | 决定 | 理由 |
|---|---|---|
| 仓库 | 公开 GitHub 仓库 | 客户端匿名调 GitHub API，不内置 token |
| 安装目录 | per-user（Velopack 默认：`%LOCALAPPDATA%\ScreenMate\`） | 覆盖更新时目录必然可写，不弹 UAC |
| 方案 | Velopack | 社区标准，替换/重启/提权/delta 这些难点都有人踩过 |
| 检查时机 | 纯手动（点按钮才查） | 行为可预测，避开 API 限流 |
| 发布载体 | GitHub Release 附件 | 仓库即唯一发布入口，无需额外服务器 |
| 代码签名 | 暂不做 | 零成本；代价是 SmartScreen 首次运行提示，写进使用说明 |
| 通道 | 只稳定版（channel 固定 `win-x64`） | 不做 beta 分支 |
| 分发形态 | 只用 Velopack installer | 版本号单一，去掉绿色 zip |
| 额外 | 不做 winget 等第三方包管理分发 | 新包入库要 winget-pkgs 维护者人工 approve，节奏不可控（2026-11-28 决定放弃） |
| 发布时机 | 先写代码 + 本地假 release 跑通；真建仓库/发 Release 前再问用户 | AGENTS.md「发布边界」要求 |

---

## 一、方案总览

### 发布侧（本地，一条命令）

```
tools\pack.ps1 -Version 1.0.0
  ├─ dotnet publish -c Release -r win-x64 --self-contained true -o dist\ScreenMate -p:Version=1.0.0
  └─ vpk pack -u ScreenMate -v 1.0.0 -p dist\ScreenMate -e ScreenMate.App.exe
             -o dist\vp -c win-x64 -r win-x64 --packTitle "ScreenMate" -i assets\tray.ico --noPortable
       └─ 产物：dist\vp\ScreenMate-1.0.0-win-x64-full.nupkg
                dist\vp\ScreenMate-win-x64-Setup.exe
                dist\vp\releases.win-x64.json   （打包后会被裁剪为“只含当前版本”）
```

### 分发侧（人工上传到 GitHub Release `v1.0.0`）

**附件必须三件套，缺一不可：**

| 附件 | 给谁用 | 缺了会怎样 |
|---|---|---|
| `ScreenMate-win-x64-Setup.exe` | 人，安装用 | 没法安装 |
| `ScreenMate-1.0.0-win-x64-full.nupkg` | 客户端更新用 | 检查得到新版本但下不下来 |
| `releases.win-x64.json` | 客户端查版本用 | **完全查不到新版本**（见 §三.1） |

### 客户端侧

```
设置窗口 →「关于」页签 → 检查更新
  → GithubSource("owner/repo") 拉取各 Release 里的 releases.win-x64.json
  → 解析出最新版本 → 与本地版本比较
  → 有新版：显示版本号 + 更新日志 + [下载并重启]
  → 下载 nupkg（优先 delta）→ 校验 SHA256
  → ApplyUpdatesAndRestart → 替换安装目录 → 重启托盘进程
```

---

## 二、为什么是 Velopack

- **事实标准**：Velopack 是 Squirrel.Windows 的精神接班人（Squirrel 2020 起停更），MIT，2.4k stars，跨平台。
- **覆盖了最难的部分**：Windows 上「运行中的 exe 不能被覆盖」这个坑，Velopack 用两进程接力解决，还附带提权、per-user 安装、delta 差分。
- **原生支持 GitHub Releases**：`Velopack.Sources.GithubSource` 直接读 GitHub Release 里的附件（源码 `src/lib-csharp/Sources/GithubSource.cs`、`GitBase.cs`）。
- **有官方 WPF 示例**：`samples/CSharpWpf`，本方案的关键 WPF 改法就照它来（§三.3）。

对比过的其他路线：

| 路线 | 为什么不选 |
|---|---|
| 自研更新器 | 逻辑不难但替换/回滚/权限要自己踩坑，且没有 delta |
| NetSparkle | 老牌但生态小于 Velopack，GitHub 源要自己搭 appcast |
| WinSparkle | C++ 原生库，.NET 用着别扭 |
| winget / scoop | 不是「应用内点击检查更新」，是另一条更新途径；新包入库还要等外部维护者 approve —— **已放弃** |
| ClickOnce / MSIX | 要证书 + 商店流程，与「本地小工具」定位不符 |

---

## 三、关键约束（照做就能工作，违反就不工作）

### 3.1 Release 里必须有 `releases.{channel}.json`

Velopack 的客户端（`UpdateManager`）不是直接看 GitHub 的 tag，而是**按名字去每个 Release 的附件里找 `releases.{channel}.json`**，解析它得到该版本对应的 nupkg 清单，再从同一个 Release 里下载 nupkg。

源码依据（`src/lib-csharp/Sources/GitBase.cs`）：

```csharp
var releasesFileName = CoreUtil.GetVeloReleaseIndexName(channel);  // releases.win-x64.json
foreach (var r in releases) {
    assetUrl = GetAssetUrlFromName(r, releasesFileName);           // 按文件名找附件
    var feed = VelopackAssetFeed.FromJson(txt);
    foreach (var f in feed.Assets) entries.Add(new GitBaseAsset(f, r));
}
```

结论：**索引文件必须跟 nupkg 放在同一个 Release 里**。channel 名（`win-x64`）决定索引文件名，两端必须一致。

### 3.2 版本号必须是 semver2，不能是四段

Velopack 明确不支持 `1.0.0.0`。我们 csproj 里的 `<Version>0.1.0</Version>` 是三段，天然合规；`AssemblyVersion` 仍会是 `1.0.0.0`（.NET 自动生成），无影响。

### 3.3 WPF 必须自己写 `Main`

WPF 会自动生成 `Program.Main`，Velopack 需要把 `VelopackApp.Build().Run()` 放在**整个启动流程的第一行**，所以要接管入口。官方 sample 的三步：

```csharp
// 1) App.xaml.cs 里自己写入口
[STAThread]
private static void Main(string[] args)
{
    VelopackApp.Build()
        .SetLogger(Log)          // 接我们自己的日志（ScreenMate.Core.Diagnostics.FileAppLog）
        .Run();                  // 必须在最前面，且只调用一次

    var app = new App();
    app.InitializeComponent();
    app.Run();
}
```

```xml
<!-- 2) csproj：覆盖 WPF 自动生成的入口 -->
<StartupObject>ScreenMate.App.App</StartupObject>

<!-- 3) csproj：App.xaml 从 ApplicationDefinition 降级为 Page -->
<ItemGroup>
  <ApplicationDefinition Remove="App.xaml" />
  <Page Include="App.xaml" />
</ItemGroup>
```

我们的 `App.xaml` 没有 `StartupUri`（启动逻辑在 `OnStartup` 里），所以第三步对现有行为无影响。

### 3.4 非安装态运行会失败

Velopack 的更新依赖安装元数据（安装时写在注册表/用户目录里的包信息）。从 `dist\ScreenMate\ScreenMate.App.exe` 直接跑、或 `dotnet run` 调试时，`UpdateManager` 会抛异常。

**UI 必须捕获这个异常并明确提示「当前不是安装版，无法检查更新」**，而不是弹一个看不懂的堆栈。

### 3.5 GitHub API 限流：60 次/小时/IP

`GithubSource` 每次检查会遍历**最近 10 个 Release**，逐个下载它们的索引文件 → 一次检查 = 约 10 次 API 请求。

对策：
- 已经是「纯手动」检查，天然低频；
- 再加一道本地节流：**距上次成功检查 < 10 分钟**则不再发请求（提示「刚检查过」）；
- 命中 403 限流时，提示「检查过于频繁，请稍后再试」。

### 3.6 未签名 → SmartScreen

不签名时，用户双击 `ScreenMate-Setup.exe` 会看到「Windows 已保护你的电脑」。使用说明里写清：点「更多信息」→「仍要运行」。

---

## 四、代码改动清单

| 文件 | 改动 |
|---|---|
| `src/ScreenMate.App/ScreenMate.App.csproj` | ① 加 `Velopack` 包引用（版本号待实施时锁定）② 加 `<StartupObject>ScreenMate.App.App</StartupObject>` ③ `App.xaml` 改 `Page` ④ `<Version>` 由打包脚本注入 |
| `src/ScreenMate.App/App.xaml.cs` | 新增 `static Main`，`VelopackApp.Build().SetLogger(...).Run()` 后再起 WPF |
| `src/ScreenMate.Core/Update/IUpdateService.cs`（新） | 接口 + DTO：`UpdateStatus`（Idle/Checking/UpToDate/Available/Downloading/Applying/Failed）、`UpdateCheckResult`、`IProgress<int>` |
| `src/ScreenMate.Core/Update/SemanticVersion.cs`（新） | semver2 解析与比较（纯逻辑，可单测；注意 Velopack 不支持四段版本） |
| `src/ScreenMate.App/Update/VelopackUpdateService.cs`（新） | Velopack 实现：查版本 / 下载 / 校验 / 应用重启；所有异常转成可读中文提示 |
| `src/ScreenMate.App/SettingsWindow.xaml(.cs)` | 新增「关于」页签：当前版本、仓库链接、「检查更新」按钮、更新日志区 |
| `tools/pack.ps1` | 增加 `-Version` 参数；publish 后调 `vpk pack`；产物从 zip 改为 vpk 三件套 |
| `tools/regression/real-screen-regression.ps1` | 产物路径参数化（现在写死 `dist\ScreenMate\ScreenMate.App.exe`） |
| `README.md` | 安装流程改为 installer；补 SmartScreen 说明、补「检查更新」说明 |
| `AGENTS.md` | 更新「发布边界」「验证」章节（发布形态从 zip 变 installer） |
| `tests/ScreenMate.Tests/` | 补 `SemanticVersion` 单测 |

### 版本号单一来源

```
pack.ps1 -Version 1.0.0
  → dotnet publish -p:Version=1.0.0     （进 AssemblyInformationalVersion）
  → 生成 version.json 放进 publish 目录  （排障时能一眼看出装的是哪个版本）
应用内「关于」页显示：AssemblyInformationalVersion 的主版本段
```

`csproj` 里的默认值改成 `0.0.0-dev`，避免「编译期写死的 0.1.0」和「实际发布的版本」打架。

---

## 五、失败与边界处理

| 场景 | 表现 | 处理 |
|---|---|---|
| 未安装版（开发态运行） | `UpdateManager` 抛异常 | 捕获 → 提示「当前不是安装版，无法检查更新」 |
| 无网络 / 超时 | 抛 `HttpRequestException` | 提示「检查失败：网络异常」+ 保留手动重试 |
| **GitHub 连接挂住（不报错也不返回）** | **实测 2026-12-05：卡在 `Retrieving latest release feed` 12 分钟**（本机到 github.com 的 CDN 有时 21s 才超时，curl 3 次里挂 1 次）。Velopack 的 HTTP **没有超时**，`CheckAsync` 也没设 → 「关于」页一直显示「正在检查更新…」，无法取消 | **已做（2026-12-10）**：检查更新加 30s 超时（`UpdateConfiguration.CheckTimeout` + `Task.WaitAsync`）+「关于」页取消按钮（检查 / 下载可取消）；发版实测遇到卡住就重试（见 docs/design/30 坑⑧） |
| GitHub 限流 403 | 抛异常 | 提示「检查过于频繁，请稍后再试」 |
| 刚检查过（<10 分钟） | 不发请求 | 提示「刚检查过（时间戳）」 |
| 下载中断 | 进度回调 | 进度条 + 取消按钮；失败后可重新下载 |
| SHA256 校验不过 | 抛异常 | 放弃本次更新，提示「下载文件校验失败」 |
| 更新后新版本起不来 | — | **MVP 不做自动回滚**。文档写明：重新下载旧版 Setup 覆盖安装即可（Velopack 保留旧版本目录，实际比这简单） |
| 用户装在 Program Files | 目录只读 | 本方案固定 per-user 安装，从源头避免；老版本用户提示重装 |

---

## 六、实施步骤

| 步 | 内容 | 完成判据 |
|---|---|---|
| M1 | `SemanticVersion` + 单测 | `dotnet test` 通过 — **已完成**（14 个用例，总 175 通过） |
| M2 | `IUpdateService` 接口 + `VelopackUpdateService` 骨架 | 能编译；未安装态不崩 — **已完成** |
| M3 | WPF 入口改造（`Main` + `StartupObject` + `App.xaml` 改 Page） | 应用能正常启动、托盘正常、单实例互斥仍生效 — **已完成**（实测启动无异常，7 个页签正常渲染） |
| M4 | 设置窗口「关于」页签 + 检查更新 UI | 能查到版本、显示日志、下载有进度 — **已完成**（未安装态正确提示“当前不是安装版”） |
| M5 | `pack.ps1` 改 vpk 流程 | 产出三件套 — **已完成** |
| M6 | **本地闭环验证**：`vpk` 本地目录当更新源（`--update-source <目录>`），装 v1.0.0 → 打 v1.1.0 → 应用内检查 → 更新 → 重启后版本号变化 | 闭环跑通 — **已完成**（实测：检查→下载 delta 178KB→打补丁→替换→重启，版本 1.0.0→1.1.0） |
| M7 | README / AGENTS.md 更新 | 文档与实际流程一致 — **已完成** |
| M8 | 建仓库 + 发第一个 Release | **已完成**：公开仓库 `maikurakiandme/ScreenMate` + Release `v1.0.0`（三件套已上传）。<br>（原计划的 winget manifest 已于 2026-11-28 放弃：人工 approve 不可控，清单与脚本已删除） |

M6 是关键闸门：更新链路必须在**不依赖 GitHub** 的情况下先验证通过，再接真实源。

---

## 七、验证清单

- `dotnet build ScreenMate.slnx`
- `dotnet test`
- `powershell -ExecutionPolicy Bypass -File tools\pack.ps1 -Version 1.0.0` → 产出三件套
- 安装 `ScreenMate-Setup.exe` → 启动 → 托盘正常 → 接管模式正常 → 插件加载正常
- 本地源闭环：检查更新 → 下载 → 重启 → 「关于」页版本号变化 → 应用功能正常
- 原有冒烟项（`--takeover` / `--settings` / `--dev-sim`）不受入口改造影响
- 有外接屏时补跑 `tools\regression\real-screen-regression.ps1`（路径参数化后）

---

## 八、发布流程（人工，M8 阶段执行，需用户先确认）

1. `git tag v1.0.0 && git push --tags`
2. 把 `dist\vp` 三件套上传为 GitHub Release `v1.0.0` 的附件
3. 写 Release notes（会显示在应用内更新日志里）
4. 后续版本重复 1–3；**`dist\vp` 要保留上一个版本的 nupkg**，vpk 才能生成 delta 包

---

## 九、待确认项

- **仓库地址**：已确认 = `https://github.com/maikurakiandme/ScreenMate`（客户端里写死在 `UpdateConfiguration.Repository`）
- ~~**winget PackageIdentifier**~~：已放弃 winget 分发（2026-11-28），此项作废
- **`vpk` 全局工具授权**：已授权并安装（`dotnet tool install -g vpk --version 1.2.161`）
- **Velopack NuGet 版本**：已锁定 1.2.161（与 vpk 版本一致）
- **delta 包**：第二个版本起自动生效（需保留上一版 nupkg，`pack.ps1` 不清空 `dist\vp`）

---

## 实施记录（M1–M7）

实施中撞到的事实差异，都已按“实际行为”修正：

1. **Velopack 1.2.161 的 `GithubSource` 不接受 `owner/repo` 简写**（官方文档写的是接受，但实测抛 `Invalid URI`）。→ 改用完整 URL `https://github.com/owner/repo`。`UpdateConfiguration.Repository` 统一存完整 URL。
2. **`VelopackLogLevel` 枚举名不是 `Info`/`Warn`**，而是 `Information`/`Warning`/`Error`/`Critical`/`Trace`/`Debug`（官方 develop 分支源码）。日志适配器已按实际枚举写。
3. **WPF 入口改造后仍正常**：应用能启动、托盘正常、单实例互斥生效、设置窗口 7 个页签（含新增「关于」）正常渲染；未安装态下 Velopack 会打 `Failed to initialize WindowsVelopackLocator` 警告，属预期行为（我们据此提示“当前不是安装版”）。
4. **安装目录不是 `%LOCALAPPDATA%\Programs\ScreenMate`，而是 `%LOCALAPPDATA%\ScreenMate\`**（Velopack 默认布局）：根目录放启动器 `ScreenMate.exe` + `Update.exe`，应用文件在 `current\`，已下载的包缓存在 `packages\`。
5. **vpk 产物名带 runtime 后缀**：`ScreenMate-<版本>-win-x64-full.nupkg`、`ScreenMate-<版本>-win-x64-delta.nupkg`、`ScreenMate-win-x64-Setup.exe`；索引名 `releases.win-x64.json`。打包时必须带 `--runtime win-x64`，否则 vpk 警告“defaulting to x86”。
6. **vpk 生成的索引是累积的**（会把历史版本的 nupkg 也列进去）。但 GitHub 的读法是每个 Release 里的索引只能列本 Release 实际存在的附件，否则客户端会把旧 nupkg 绑定到新 Release → 下载 404。→ `pack.ps1` 在打包后把索引裁剪为“只含当前版本”。
7. **vpk 会在打包时校验入口**：`Verified VelopackApp.Run() in 'System.Void ScreenMate.App.App::Main(System.String)'`——入口改造写错会当场暴露，不用等到运行时。

### v1.1.0 发布结果（2026-11-28）

Release `v1.1.0`（https://github.com/maikurakiandme/ScreenMate/releases/tag/v1.1.0）含四个附件：

```
ScreenMate-win-x64-Setup.exe               82.8 MB   sha256:f0e5eb9d…
ScreenMate-1.1.0-win-x64-full.nupkg         75.6 MB   sha256:3839624d…
ScreenMate-1.1.0-win-x64-delta.nupkg        0.2 MB   sha256:2e56731c…
releases.win-x64.json                        6.8 KB   （只含 1.1.0 的 full/delta 两条）
```

**真实更新链路实测**（本机装的是 v1.0.0，直接跑已安装程序的 `--update-now`）：

```
[自更新] 下载进度 100%
[自更新] 下载：ReadyToInstall / 下载完成，重启后生效。
[自更新] 应用更新并重启。
→ %LOCALAPPDATA%\ScreenMate\current\version.json = 1.1.0
→ 发布版启动自检：plugins=7，token-usage 占位提示正常
```

⚠ 注意：**索引里列了什么，就必须把什么传上去**（本次索引含 full + delta 两个 nupkg，就两个都传了）。
只传 full 而索引里留着 delta 条目 → 客户端选 delta 时 404。

### v1.2.0 发布结果（2026-11-28）

Release `v1.2.0`（https://github.com/maikurakiandme/ScreenMate/releases/tag/v1.2.0，tag → commit `c6dcbbd`）含四个附件：

```
ScreenMate-1.2.0-win-x64-Setup.exe        82.8 MB   sha256:1547f561…
ScreenMate-1.2.0-win-x64-full.nupkg      75.6 MB
ScreenMate-1.2.0-win-x64-delta.nupkg     0.2 MB
releases.win-x64.json                     5.4 KB   （只含 1.2.0 的 full/delta 两条）
```

**发布方式**：这次用 `tools/publish_github_release.py` 直接走 GitHub API（凭据取自 git credential manager，不落盘、不进日志），
创建 release + 上传附件 + 校验 tag 指向。脚本可重复执行（已存在的附件会跳过），发布中途断网也能续传。

**真实更新链路实测**（本机装的是 v1.1.0，直接跑已安装程序的 `--update-now`）：

```
[自更新] 下载进度 100%
[自更新] 下载：ReadyToInstall / 下载完成，重启后生效。
[自更新] 应用更新并重启。
→ %LOCALAPPDATA%\ScreenMate\current\version.json = 1.2.0（builtAt 15:34）
→ 应用自动重启后正常启动
```

⚠ 网络前提：这台机器到 `github.com` 时通时不通，到 `api.github.com` / `uploads.github.com` / `objects.githubusercontent.com` 直连正常。
所以**走 API 发布比走 git push 稳**（git push 偶尔要重试几次）。

### M8 真实 GitHub 链路验证结果（实测）

线上仓库：`https://github.com/maikurakiandme/ScreenMate`（公开，MIT），Release `v1.0.0` 含三件套：

```
ScreenMate-win-x64-Setup.exe          82.8 MB   sha256:733189ea…
ScreenMate-1.0.0-win-x64-full.nupkg    75.6 MB   sha256:cec6d170…
releases.win-x64.json                   260 B    sha256:8a09d9a0…
```

验证方式：装 1.0.0 → 临时发一个 v1.0.1（带 180KB delta）→ 让客户端对着**线上仓库**检查更新 → 验证完删掉临时版本。实测：

```
[自更新] 检查：UpdateAvailable / 发现新版本 1.0.1
velopack: Found 1 delta release(s) between 1.0.0 and 1.0.1 → Downloading delta 1.0.1
          All delta patches applied → Package version 1.0.1 applied successfully
安装目录 version.json = 1.0.1
删除 v1.0.1 后再查：UpToDate / 已是最新版本（1.0.0）
```

**即：GitHub API 读索引 → 从 CDN 下载 delta → 校验 → 打补丁 → 替换安装目录 → 自动重启，全链路跑通。**

### M6 闭环验证结果（实测）

```
装 ScreenMate-1.0.0-win-x64-Setup.exe /quiet   → %LOCALAPPDATA%\ScreenMate\current\version.json = 1.0.0
ScreenMate.App.exe --update-now --update-source <dist\vp>
  [自更新] 检查：UpdateAvailable / 发现新版本 1.1.0
  [自更新] 下载进度 70% → 100%
  [自更新] 下载：ReadyToInstall / 下载完成，重启后生效。
  [自更新] 应用更新并重启。
  velopack 日志：Downloading delta 1.1.0 → Successfully applied 1 delta patches in 9.03s
                 Package version 1.1.0 applied successfully.
安装目录 version.json = 1.1.0，应用自动重启后正常启动
```

**delta 确实生效**：网络下载只有 **178KB**（对比 full 包 79MB），9 秒是本地解包 + 打补丁 + 重组的时间。裁剪索引没有破坏 delta（base 来自本地 `packages\` 里安装时留下的 nupkg）。

已把 Velopack 记入 docs/design/01「计划依赖」。

## 十 · 进程生命周期约定（2026-11-28 真机事故复盘）

**事故现象**：本机安装的 ScreenMate 点快捷方式「无反应」，托盘也没有；日志里每次启动都停在 Velopack 钩子那几行。

**根因**：`--update-now`（命令行自更新）模式走的是「BuildApplication 里提前 return」的分支 —— 它不建托盘图标，但**进程继续活着**，并且一直占着单实例互斥体 `Local\ScreenMate.SingleInstance`。那次更新因为本机到 github.com 不通而失败（网络错误），于是这个「没有界面、也不退出的」实例就一直挂着。之后每次点图标 → 新实例判定「已有实例」→ 直接 `Shutdown()` → 用户看到的就是「点击后无反应」。

**由此定下的两条约定（违反就会复现这次事故）**：

| 约定 | 说明 |
|---|---|
| 命令行模式必须自己结束进程 | `--update-now` 无论成功、失败、无更新可更，都要在流程结束后释放互斥体并退出进程（`Environment.Exit`）；成功路径上 `BeforeApply` 已经先释放互斥体，Velopack 重启的新实例才拿得到 |
| 单实例判定不能只看「是不是第一个构造者」 | 改成「带超时的 `WaitOne`」：已有实例正在退出（更新重启 / 崩溃残留）时，等一下就能接管；真的已有实例在跑，则发「显示请求」事件通知它弹托盘提示，然后自己退出 —— 永远不能静默退出让用户以为程序坏了 |

**第二个实例的可见反馈**：命名事件 `Local\ScreenMate.ShowRequest`（AutoReset）。第一个实例后台线程等它；第二个实例 `TryOpenExisting` + `Set`。收到信号的第一个实例弹托盘气泡「ScreenMate 已在运行，托盘图标就是它」。

### v1.3.2 发布结果（2026-11-28）

**事故**：本机安装的 ScreenMate 点图标「无反应」、托盘也没有。日志里每次启动都停在 Velopack 钩子那几行。

**根因**：`--update-now`（命令行自更新）走的是「BuildApplication 提前 return」的分支 —— 不建托盘图标，但**进程继续活着**，一直占着单实例互斥体 `Local\ScreenMate.SingleInstance`。那次更新因为本机到 github.com 不通而失败（网络错误），这个「没界面也不退出」的实例就一直挂着；之后每次点图标 → 新实例判定「已有实例」→ 直接 `Shutdown()` → 「点击后无反应」。

**修复**（详见本章第十节「进程生命周期约定」）：

1. `--update-now` 无论成功/失败都在流程结束后释放互斥体并退出进程；
2. 单实例判定改成「带 3s 超时的 `WaitOne`」：已有实例正在退出时新实例直接接管；
3. 真的已有实例在跑时，通过命名事件 `Local\ScreenMate.ShowRequest` 通知它弹托盘提示，不再静默退出。

**发布**：Release `v1.3.2`（Setup / full.nupkg / delta.nupkg / `releases.win-x64.json` 四件套）已上传 → https://github.com/maikurakiandme/ScreenMate/releases/tag/v1.3.2

**本机实测**：

```
本机网络：github.com 不通（需走本地代理 127.0.0.1:7897 才能 git push）、api.github.com 直连通
git -c http.proxy=http://127.0.0.1:7897 push origin main      → ff7e9ed
python tools/publish_github_release.py --version 1.3.2 ...     → release id=461617046，4 个附件全 OK
装 ScreenMate-1.3.2-win-x64-Setup.exe --silent                 → version.json = 1.3.2
  ⚠ 静默参数是 --silent，/quiet 无效（会弹 GUI 向导卡住）
ScreenMate.App.exe --update-now                                 → 检查：UpToDate / 已是最新版本（1.3.2）
                                                              → 「命令行模式结束，退出进程」→ 进程确实没了 ✅
第二个实例启动                                                 → 「检测到已有实例在运行，本次启动退出。」
                                                              → 首个实例「收到第二个实例的『显示请求』→ 托盘提示已在运行。」✅
```

**教训**：`--update-now` 这类「跑完就走的命令行模式」最危险的不是功能不对，而是**进程不退出**。任何命令行入口都必须在 `finally` 里释放单实例锁并结束进程。

## 附录 · 事实核对来源

| 结论 | 来源 |
|---|---|
| WPF 需自写 `Main` + `<StartupObject>` + `App.xaml` 改 `Page` | `velopack/velopack` 仓库 `samples/CSharpWpf/`（App.xaml.cs、CSharpWpf.csproj、README.md） |
| `GithubSource` 从每个 Release 里找 `releases.{channel}.json` | `src/lib-csharp/Sources/GitBase.cs`、`GithubSource.cs` |
| `vpk pack` 参数：`--packId/-u`、`--packVersion/-v`、`--packDir/-p`、`--mainExe/-e`、`--outputDir/-o`、`--channel/-c`、`--icon/-i`、`--delta` | `src/vpk/Velopack.Vpk/Commands/Packaging/PackCommand.cs`、`OutputCommand.cs` |
| 版本必须 semver2、不支持四段 | 官方文档 Packaging → Creating your first release |
| channel 与索引文件名的对应关系 | 官方文档 Packaging → Channels |
| GitHub API 未认证限流 60 次/小时/IP | 官方文档 Update Sources → GithubSource |
| 产物清单（nupkg / Setup.exe / Portable.zip / releases.{channel}.json） | 官方文档 Packaging → Release output |
