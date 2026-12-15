ScreenMate 插件模板（4 步变成你自己的插件）
================================================

第 1 步：复制整个 plugin-template 文件夹，改名为你的插件名（比如 my-weather）。
        （在资源管理器里复制粘贴即可）

第 2 步：打开 manifest.json，改这两行——id 必须是小写字母/数字/横线，不能和别的插件重名：
            "id":   "my-weather",
            "name": "我的天气"
        顺便填两个可选字段（设置菜单里靠它们区分插件，建议填）：
            "icon":        "🌤",          一个 emoji 或图标文字
            "description": "显示当前天气与温度"   一句话说明

第 3 步：打开 index.js，把里面的内容换成你要显示的东西。
        注意三点：
          · 脚本由宿主包在独立作用域里执行（不用再套 IIFE，样式也只作用在自己的卡片里）
          · 定时刷新用托管版 ctx.setInterval / ctx.clearInterval（页面被遮挡时宿主自动暂停）
          · 用户在 ScreenMate 设置界面改的选项，从 ctx.settings 里取

第 4 步：把插件文件夹用 tools/package-plugin.ps1 打成 .ScreenMate 包，双击安装（或在
        ScreenMate → 设置 →「插件」→「导入插件…」里选包）。

装好后插件会出现在副屏仪表盘上；想调整位置用托盘「编辑副屏布局…」（直接在副屏上拖卡片），
不想用了在设置里点「卸载」。

可用能力（数据桥，详见 docs/design/02-plugin-api-v1.md）：
  ctx.bridge.call("time.now")        当前时间（需要 manifest 里声明 "permissions": ["time"]）
  ctx.bridge.call("system.stats")     CPU / 内存（需要 "permissions": ["system-stats"]）
  ctx.bridge.call("net.fetch", {url})  联网取数据（需要 "permissions": ["net"]）
  ctx.bridge.call("settings.get")     读本插件的设置
  ctx.bridge.call("settings.set", {values: {...}}) 写本插件的设置
  ctx.light.set({color,intensity,radius,falloff})  注册自己的氛围光源（参考 plugins/lamp）
  ctx.setInterval(fn, ms) / ctx.clearInterval(h)   托管定时器
  ctx.onSizeChanged / @container 查询             卡片尺寸自适应（见 plugins/clock、weather）
