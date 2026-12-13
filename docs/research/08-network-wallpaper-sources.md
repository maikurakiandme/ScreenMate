# 网络壁纸来源选型 —— 2026-12-12

> **结论**：选 **必应每日图片 / 随机美图（Lorem Picsum）/ 地球每日照（NASA EPIC）** 三个来源，
> 全部**零配置**（不注册、不登录、不填 API key），装上就能用（用户硬约束）。
> 实现 = 下载到本地缓存 → 复用现有「文件夹轮播」管线（`WallpaperHost` 零改动）。

## 选型约束

用户明确：「网络壁纸不需要任何配置，不需要登录或者密码之类的，要注意可用性」→
**要 key 的（Unsplash / Pexels / Pixabay / Wallhaven / Openverse）全部出局**。

## 实测（2026-12-12，本机网络直连）

| 候选 | 接口 / 直链 | 实测 | 结论 |
|---|---|---|---|
| **必应每日图片** | `bing.com/HPImageArchive.aspx?format=js&idx=0&n=8` | 200，近 8 天 1920×1080 + 版权 | ✅ 选中 |
| **随机美图（Picsum）** | `picsum.photos/seed/{date}-{n}/1920/1080` | 200，真图 306KB | ✅ 选中（按日期种子，同一天稳定） |
| **地球每日照（EPIC）** | `epic.gsfc.nasa.gov/api/natural` + archive png | 200 / 200（583KB PNG） | ✅ 选中 |
| NASA APOD | `apod.nasa.gov/apod/astropix.html` | 200 但**视频日无图**、页面已迁 WordPress | ❌ 不可靠 |
| Wikimedia / Wallhaven / Openverse | 各 API | DNS / 连接失败（本机网络） | ❌ 可达性差 |
| 必应 Spotlight（Windows） | `fd.api.iris.microsoft.com` | 200 但「No eligible content」 | ❌ 不稳定 |
| LoremFlickr / source.unsplash | — | 500 / 503 | ❌ 已半死 |

## 实现要点

- **纯逻辑在 `Content/NetworkWallpaperSources`**（URL 构造 + 清单 JSON 解析，fixture 可单测）；
  缓存与刷新在 `Content/NetworkWallpaperCache`（注入 `INetworkFetcher`，不碰真网也能测）。
- **下载到 `%APPDATA%\ScreenMate\wallpaper-cache\<来源>\`** → 当「文件夹壁纸」轮播（现有管线零改动）。
- **刷新语义**（单测覆盖）：幂等（已下载不重拉）、**换天 + 断网时旧缓存不清**
  （「断网壁纸不消失」；只有本轮真的拿到新图才清旧图）、文件先写 .tmp 再移入（不落半张图）。
- App 编排在 `Coordinators/NetworkWallpaperCoordinator`：设置保存 / 启动 + 每 12 小时刷新。

## 已知边界

- 网络图片的版权归属各来源（必应含署名文案、EPIC = NASA 公有领域、Picsum = Unsplash 摄影师）；
  壁纸是个人桌面用途，署名信息保留在日志里。
- 必应的图是「每日一张、保留近 8 天」；Picsum 每天换一批种子图；EPIC 是每天的地球全景。
