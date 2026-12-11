# 05 副屏场景（内容编排 / 一键切换）

> 状态：**已确认**（2026-11-18，M6）。M4/M5 让插件「装得上、有得装」，M6 解决「此刻显示什么」——
> 副屏内容随场景一键切换（工作 / 休息 / 专注），而不是所有插件永远挤在一起。

## 结论

- **场景（Scene）= 一组内容预设**：显示哪些插件（含顺序）+ 壁纸设置 + 仪表盘列数。一键切换，秒级生效。
- **白名单语义**：场景列出的插件才显示，没列出的一律隐藏。这样「专注场景」才能真的安静
  （若用黑名单，新装插件会漏进所有场景，专注场景就不专注了）。
- **场景是预设快照，不是第二套状态**：运行时唯一的真相仍是 `settings.json` 的当前设置；
  「应用场景」= 把快照写回当前设置 → 走既有 ApplySettings 流程（壁纸重载 + 清单重写 + 仪表盘重载）。
- **入口**：托盘右键「场景」子菜单（勾选当前场景，点击即切换）；
  设置窗口的「**显示**」页底部「内容预设」区（创建/更新/重命名/删除/应用）——
  2026-12-11 起场景不再单独占一页（它本来就是「副屏上显示什么」的一种预设，单独一页反而割裂）；
  CLI `--scene <名称或id>`（开机自启参数、桌面快捷方式按场景拉起）。
- **不做**：定时自动切换（**已实现后于 2026-12-11 整体删除** —— 用户认为没必要，见
  [docs/archive/07-scene-schedule.md](../archive/07-scene-schedule.md)）、场景热键、每场景独立的插件配置值（插件设置是全局的）。

## 数据模型

```csharp
// Core/Settings/Scene.cs
public sealed class Scene
{
    string Id;                       // 稳定标识（生成后不变，重命名不受影响）
    string Name;                     // 显示名（如「工作」「专注」）
    int DashboardColumns;
    string WallpaperPath;            // 空 = 无壁纸；文件 = 单图/单视频；目录 = 轮播
    int WallpaperIntervalSeconds;
    WallpaperOrder WallpaperOrder;
    WallpaperFit WallpaperFit;
    List<string> PluginIds;          // 显示哪些插件 + 顺序（白名单，按此顺序排）
}
```

- `AppSettings.Scenes : List<Scene>`（只增不删不改语义）；
- `AppSettings.ActiveSceneId : string`（当前场景标记，供托盘勾选显示；不参与运行时行为）。

## 应用语义（Scene.ApplyTo，纯逻辑可单测）

```
columns / wallpaper*     ← 场景快照
PluginOrder              ← 场景 PluginIds ∩ 已安装（保留场景顺序）
DisabledPlugins          ← 已安装 − 场景 PluginIds（没列出的一律禁用）
ActiveSceneId            ← 场景 Id
```

- 场景里记了但已被卸载的插件：跳过，不报错；
- 新装的插件：不进任何场景 → 切场景时隐藏；想看就「更新为当前设置」把新插件补进场景；
- 切换后走既有 `ApplySettings`：热键不变（全局项，不属于场景）、壁纸重载、插件清单重写、仪表盘重载。

## 模块归属

| 关注点 | 位置 |
|---|---|
| 场景模型与应用语义（纯逻辑） | `src/ScreenMate.Core/Settings/Scene.cs` |
| 场景列表与当前场景标记 | `src/ScreenMate.Core/Settings/AppSettings.cs`（`Scenes` / `ActiveSceneId`） |
| 切换编排（写设置 → ApplySettings → 托盘提示） | `src/ScreenMate.App/App.xaml.cs`（`ApplyScene`、`--scene` 参数） |
| 托盘「场景」子菜单（每次打开菜单时重建，永远反映最新列表） | `src/ScreenMate.App/Tray/TrayIconController.cs` |
| 场景管理（创建/更新/重命名/删除/应用） | `src/ScreenMate.App/SettingsWindow.xaml(.cs)`（「场景」页签） |

## 验证

- 单测：ApplyTo 的字段快照、白名单禁用、顺序保持、已卸载插件跳过、ActiveSceneId 标记、CreateFrom 快照正确。
- 真机：`--dev-preview --scene 工作` → 日志「已切换场景：工作」+ 仪表盘按场景重载；
  托盘右键「场景」子菜单勾选/切换；设置页创建/删除场景。
