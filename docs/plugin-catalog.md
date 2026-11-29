# ScreenMate 插件目录

> 能装到副屏上的插件清单，以及「怎么装」「怎么把自己写的插件发出去」。
> 设计背景见 [docs/design/16-plugin-supply.md](design/16-plugin-supply.md)，
> 插件 API 见 [docs/design/02-plugin-api-v1.md](design/02-plugin-api-v1.md)。

## 装插件的三种方式

| 方式 | 适用 | 步骤 |
|---|---|---|
| **一键装示例** | 随程序附带的示例插件 | 设置 → 插件 → 底部「示例插件」区 → 点「安装」 |
| **导入 zip** | 别人发来的插件包 | 托盘右键「导入插件…」→ 选 `.zip` |
| **从目录安装** | 自己电脑上还没打包的插件文件夹 | 设置 → 插件 →「从目录安装…」→ 选文件夹 |

装完插件会立刻出现在副屏仪表盘上；不想要了，在设置 → 插件 → 该插件 →「卸载」。

## 内置插件（随程序发布，开箱可用）

| 插件 | 做什么 | 要配置吗 |
|---|---|---|
| 🕐 时钟 | 大号时钟 + 日期 | 不用 |
| 📅 月历 | 当月日历 | 不用 |
| ⏳ 倒数日 | 距离某个日子还有几天 | 不用 |
| ✅ 待办 | 清单（按住 Alt 可勾选/新增） | 不用 |
| 📈 系统监控 | CPU / 内存 / 磁盘 / 网络 | 不用 |
| 🌤 天气 | 天气与温度 | 填城市（走公开接口，无需密钥） |
| 💰 Token 用量 | MiniMax / MiMo 额度与重置倒计时 | 填订阅 Key（由本机 DPAPI 代持） |

## 示例插件（随程序发布，点一下就能装）

这三个是**示例**：代码短、注释全，专门用来演示插件 API 的三种典型用法。
装在副屏上也是真能用的，不是摆设。

| 插件 | 演示什么 | 要配置吗 |
|---|---|---|
| 🍅 番茄钟 | 计时状态持久化（`settings.set`）+ 副屏交互 + 定时器收尾 | 不用（时长可改） |
| 📝 速记 | 副屏上直接输入并保存 | 不用 |
| 💬 每日一句 | `net.fetch` 联网取数 + 缓存 + 断网降级 | 不用（走公开接口） |

> 示例插件**不需要任何 API Key**——这是刻意约束：装完就能用。

## 自己写一个插件发出去

三步：

**① 写**

```
my-plugin/
├── manifest.json   # 必填：id / name / version / apiVersion / entry
├── index.js        # 必填：插件逻辑（必须用 IIFE 包起来）
└── style.css       # 可选
```

最快的起点：设置 → 插件 →「打开模板目录」，复制 `plugin-template` 改。
写的时候注意三件事（模板 README 里也有）：

- 脚本必须用 `(function () { ... })();` 包起来——所有插件共用同一个页面作用域，
  顶层 `let/const` 重名会让后加载的插件**静默失效**（不报错，就是不工作）；
- 定时器要在 `onVisibilityChanged(false)` 时停掉，别让副屏看不见时还在空转；
- 需要密钥时**不要**把 Key 写进插件设置（那是明文 JSON），
  也不要在插件里直接带 Key 请求（别的插件能伪造你的 pluginId）——
  正确做法见 [docs/design/12-token-usage-plugin.md](design/12-token-usage-plugin.md)。

**② 打包**

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\package-plugin.ps1 -Path <插件目录>
```

产出 `dist\plugins\<id>-<version>.zip`（`manifest.json` 在包根）。
脚本会校验 id、`apiVersion`、入口文件存在，并排除 `.git` / `node_modules` 等杂物。

**③ 发**

把 zip 放到任何能让人下载到的地方（GitHub Release、网盘、IM 里发文件都行），
告诉对方「ScreenMate → 托盘右键『导入插件…』→ 选这个 zip」。

## 目录维护约定

- **插件 id 全局唯一**：小写字母/数字/点/横线/下划线，且不以符号开头；
- **内置 id 是保留 id**：用户插件不能与内置插件同名（否则能顶掉内置插件的密钥声明）；
- 插件目录里的插件都要**能独立运行**：不依赖别的插件、不需要密钥；
- 新增示例插件 = 在 `examples/plugins/<id>/` 放一个目录 + 在本页表格加一行。
