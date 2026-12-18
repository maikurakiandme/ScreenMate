ScreenMate 插件模板（规范：docs/design/42-plugin-standard.md）
==============================================================

一个插件 = 一个目录：
  manifest.json   必须   声明（id / 名称 / 版本 / 能力 / 设置项 / 分类…）
  index.js        必须   入口（生命周期：init → start → dispose）
  style.css       可选   样式（只在自己的卡片里生效，只用设计 token）
  assets/…        可选   图片等本地资源

第 1 步：复制整个 plugin-template 文件夹，改名成你的插件名（比如 my-weather）。

第 2 步：改 manifest.json
  · id            小写字母/数字/点/横线/下划线，不能和别的插件重名
  · name          显示名称（≤48 字）
  · version       语义化版本（如 1.0.0）
  · description   一句话说明（显示在设置菜单里）
  · author        作者 / 发布者（≤64 字）
  · license       许可证（如 MIT）
  · iconGlyph     Segoe Fluent Icons 码位（四位十六进制，先用 tools 验证再填）
  · category      time / calendar / productivity / system / weather / finance / media / ambient / other
  · size / minSize  网格占用（1..4 格）与最小可读尺寸（CSS 像素）
  · permissions   能力白名单：可获得的能力见 docs/design/42 的「能力表」
  · settings      用户可配置项（boolean / string / number / select）

第 3 步：改 index.js。硬规矩：
  · 脚本整体用 (function () { ... })(); 包起来
  · 定时刷新用托管版 ctx.setInterval / ctx.clearInterval（不要裸调 setInterval）
  · 状态放在注册对象上（this.xxx），不要在文件顶层放可变状态 → 重挂才是干净实例
  · 设置 / 网络 / 存储里的文字先转义（escapeHtml）再拼 HTML，或直接用 textContent
  · 颜色不写在 JS 里：CSS 用 token；品牌色/数据色写进 manifest 的 theme.providers，用 ctx.theme 读
  · 网络只走 ctx.bridge.call("net.fetch", …)；密钥用 manifest 的 secrets + net.fetchSecret
  · 本地缓存放 ctx.storage（按插件隔离的键值存储），不要用 localStorage

第 4 步：自查 + 打包
  · 仓库内插件跑 python tools/check-plugins.py（manifest / JS / CSS 规则门禁）
  · 打包：powershell -NoProfile -ExecutionPolicy Bypass -File tools\package-plugin.ps1 -Path <插件目录>
  · 产出 dist\plugins\<id>_plugin-<version>.ScreenMate，双击安装或「设置 → 插件 → 导入插件…」

可用能力（ctx）：
  ctx.root                        卡片内容容器（Shadow DOM 内）
  ctx.settings                    当前设置快照（变更时回调 onSettingsChanged）
  ctx.size                        当前卡片像素尺寸（变化时回调 onSizeChanged；CSS 可用 @container）
  ctx.plugin                      { id, name, version }
  ctx.appearance                  { performanceTier, reducedMotion, highContrast, colorScheme }
  ctx.theme                       manifest 的 theme.providers
  ctx.storage.get/set/remove      按插件隔离的键值存储（JSON 值，异步）
  ctx.bridge.call(method, params) 数据桥（需要 manifest 声明对应 permissions）
  ctx.setInterval / clearInterval 托管定时器
  ctx.light.set / clear           氛围光源（规范 docs/design/42 §4.2）

生命周期回调（都可选，除 init 必须）：
  init(ctx) · start() · onSettingsChanged(settings) · onSizeChanged({w,h})
  onInputModeChanged(mode) · onVisibilityChanged(visible) · onAppearanceChanged(appearance) · dispose()

完整规范与示例见 docs/design/42-plugin-standard.md 与 plugins/ 下的内置插件。
