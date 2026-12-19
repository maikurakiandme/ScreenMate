# 03 插件管理（导入 / 排序 / 卸载）

> 状态：**已确认**（2026-11-18，M4）。目标：让「插件机制」这个产品承诺真正可用——用户不碰命令行就能装、卸、排插件。
> 前置：M1–M3 已落地托盘接管、仪表盘、插件加载（本地目录）、过界手势、壁纸层、开机自启。

## 结论

- **导入**：支持 **zip 包**（主路径）与**本地目录**（次路径）。安装位置固定 `%APPDATA%\ScreenMate\user-plugins\<manifest.id>\`，
  安装过程：解包到暂存目录 → 校验 manifest → 校验入口文件存在 → 同 id 已存在则升级替换（备份旧目录 → 换新 → 读回校验 → 失败回滚）→ 目录原子改名到目标位置。
- **排序**：顺序存在 `settings.json` 的 `PluginOrder`（插件 id 数组）。插件清单写出时按此顺序排列，
  仪表盘页面按清单数组顺序追加 DOM → 顺序即时生效，无需改前端协议。
- **卸载**：仅用户插件可卸载；删插件目录 + 删该插件的设置文件 + 从 `DisabledPlugins`/`PluginOrder` 中清理。
  内置插件（随包）不可卸载，界面按钮置灰。
- **不做**（本轮）：拖拽排序（用上移/下移按钮）、在线分发与依赖管理、签名校验（v1 信任模型 = 本地即信任）。

## 安装流程（细节）

```
zip / 目录
   ↓ 解包 / 复制到 %APPDATA%\ScreenMate\tmp\install-<guid>\package\
   ↓ 定位 manifest.json
   │   ├─ package\manifest.json            → 插件根 = package
   │   └─ package\<子目录>\manifest.json    → 插件根 = 该子目录（兼容多包一层）
   │        （若多个子目录都含 manifest → 拒绝，提示一次只装一个）
   ↓ PluginManifestParser.Parse（apiVersion 不匹配 → 拒载）
   ↓ id 合法性：^[a-z0-9][a-z0-9._-]{0,63}$；入口文件必须存在且不越出插件根
   ↓ 目标目录已存在 → 升级替换：旧目录移到暂存备份 → 新目录改名到位 → 读回校验 → 失败把备份搬回
   ↓ Directory.Move(插件根 → user-plugins\<id>)   ← 同卷改名，原子
```

暂存目录刻意**不放**在 `user-plugins\` 下：加载器会扫描该目录，暂存中的半成品会被误当成插件。

## 安全约束

| 风险 | 处理 |
|---|---|
| Zip Slip（`../` 路径穿越） | 逐条目校验解包后绝对路径必须位于目标目录内，否则整包拒绝 |
| Zip 炸弹 | 单包文件数 ≤ 500、解压后总体积 ≤ 64MB |
| 目录安装越界 | 复制时跳过重解析点（符号链接/联接），并套用同样的数量与体积上限 |
| manifest 入口越界 | `entry` 解析后必须仍在插件根内 |
| 卸载误删 | 插件 id 必须匹配 id 字符集；目标路径必须仍在 `user-plugins\` 内 |
| 覆盖既有插件 | 同 id 再次导入 → 升级替换：先备份旧目录，换新后读回校验，失败原样回滚 |

## 数据模型变化

- `AppSettings.PluginOrder : List<string>` —— 插件 id 的显示顺序（新字段，只增不改）。
- `PluginSource.IsBuiltIn` / `PluginDescriptor.IsBuiltIn` —— 区分内置与用户插件（决定能否卸载）。
- `PluginLoader` 接受顺序表：命中顺序表的按表排在前，未列出的按 id 字母序追加到末尾。

## 模块归属

| 关注点 | 位置 |
|---|---|
| 解包/复制/校验/安装/卸载（纯文件操作） | `src/ScreenMate.Plugins/PluginInstaller.cs` |
| 加载与排序 | `src/ScreenMate.Plugins/PluginLoader.cs` |
| 编排（安装/卸载后写清单 + 重载仪表盘 + 持久化设置） | `src/ScreenMate.App/Hosting/PluginService.cs` |
| 设置界面（导入/卸载/上移/下移） | `src/ScreenMate.App/SettingsWindow.xaml(.cs)` |
| 托盘快捷导入 | `src/ScreenMate.App/Tray/TrayIconController.cs` |

## 验证

- 单测：zip 安装成功、目录安装成功、路径穿越包被拒、apiVersion 不匹配被拒、同 id 导入升级替换 / 失败回滚、
  卸载删除目录、非法 id 卸载被拒、顺序表生效。
- 手动：`--dev-preview` → 设置 → 插件 → 导入 zip → 插件出现在仪表盘 → 上移/下移 → 卸载 → 仪表盘同步。
