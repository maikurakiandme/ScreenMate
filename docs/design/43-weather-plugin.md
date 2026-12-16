# 43 天气插件 v2（全量信息 + 天气场景动画）

> 状态：**现行**（2026-12-16 设计，用户已确认四项决策）。
> 范围：`plugins/weather/` 重写（manifest 1.1.0 → 2.0.0）。**零宿主改动、零插件规范改动**——
> 全部能力都在 [42 插件规范](42-plugin-standard.md) 的既有契约内实现。

## 结论先行

四条需求的落地方式（2026-12-16 用户确认的决策）：

| 需求 | 方案 | 备选（为什么不做） |
|---|---|---|
| ① 像完整天气 app | open-meteo 实况 + 24h 逐时 + 7 天 + 空气质量 + 天文（日出日落 / 月相本地推算） | 和风 / 高德等需申请密钥（密钥代持链路只对内置插件开放，且引入密钥管理成本） |
| ② 当前位置 + 多地点（区县级） | 「自动定位」= IP 定位（`ipwho.is` + bigdatacloud 反查出中文区县标签）；地点列表 = 设置项 `locations` 文本（逗号分隔）+ 卡片顶部多地点概览条点选切换；地理编码 = open-meteo → Photon 兜底 | Windows 定位服务（要加 `location` 权限、改 42 / 白名单 / 门禁 / 授权流程，且台式机上实际精度与 IP 同级）；宿主设置做可视化列表编辑器（要扩 manifest settings schema + WPF 页，属宿主功能开发） |
| ③ 极细致天气匹配动画 | **纯 CSS 分层场景**（天空 / 云 / 雨丝 / 雪花 / 雾 / 星光 / 日月 / 闪电 / 彩虹），JS 只做状态切换与随机闪电调度（托管定时器） | canvas + `requestAnimationFrame` 粒子系统（42 §六明文禁止卡片内 rAF 循环；100 卡 + 4K@60 目标下有 GPU 风险） |
| ④ 动态响应布局 | `@container` 宽度断点 + `onSizeChanged` 高度紧凑态，降级链 = 逐时条 → 详情格 → 概览条，`minSize 120×80` 只保温度 | — |

## 一、数据源（全部免密钥 https，插件只走 `net.fetch`）

| 能力 | 端点 | 说明 |
|---|---|---|
| 实况 / 逐时 / 逐日 / 日出日落 / UV / **分钟级降水** | `api.open-meteo.com/v1/forecast` | 一次请求带全 `current + hourly + daily + minutely_15`；`timezone=auto` |
| 空气质量 | `air-quality-api.open-meteo.com/v1/air-quality` | `us_aqi + pm2_5 + pm10 + ozone`（**没有 `chinese_aqi`**，实测报错；AQI 按美标分档并标注） |
| 地理编码 | `geocoding-api.open-meteo.com/v1/search` → **`photon.komoot.io/api/` 兜底** | open-meteo（GeoNames）对中国区县覆盖差（「武侯区 / 朝阳区 / 余杭区」查不到），**CJK 查询 Photon 优先**（OSM 数据区县级全命中）；Nominatim 在境内网络不可达，不用 |
| 自动定位 | `ipwho.is/` → `api.bigdatacloud.net/data/reverse-geocode-client?localityLanguage=zh` | IP → 坐标；反查出中文标签（如「成都市 · 青羊区」）。精度 = 城市级（IP 的物理极限），区县级靠手动地点 |

- 两个请求都经宿主 `NetProxy`（禁内网、超时、体积上限），无新增权限（`permissions: ["net"]` 不变）。
- 隐私：自动定位会把本机 IP 发给 `ipwho.is`（任何联网都会向目标服务器暴露 IP）；
  除定位与天气查询外不发任何用户数据。
- 缓存：`ctx.storage`（`weather.cache` 上限 8 条、`weather.active`）；断网显缓存，不空屏。

## 二、场景动画（纯 CSS，宿主动画预算内）

分层场景（`.wx-scene`，`aria-hidden`，每层 = 一个 div + 渐变 + keyframes，无逐粒子 DOM）：

| 层 | 触发 | 动画 |
|---|---|---|
| 天空渐变 | 全部 | 昼 / 暮（日出日落 ±40min）/ 夜 三套色板插值切换（渐变整体换值，不补间） |
| 星光 | 夜 + 少云 | 双层星点 tile 闪烁（透明度） |
| 日 / 月 | 白天 / 夜晚 | 位置沿日弧移动（按日出日落插值）、光晕脉动、日光线缓转；月面带**相位阴影**（本地推算月相） |
| 云 | 多云 / 阴 / 雨雪雷 | 2 层软云团漂移（translateX 循环），云量→透明度、天气族→云色 |
| 雨丝 | 毛毛雨 / 雨 / 阵雨 / 雷雨 | 3 层斜纹 `repeating-linear-gradient` 背景位移下落；**斜度 = 风向**、密度/速度 = 雨强 |
| 雪花 | 雪 | 2 层点阵 tile 飘落 + 摆动漂移，密度 = 雪强 |
| 雾带 | 雾 | 横向软带缓慢平移 |
| 闪电 | 雷暴（95/96/99） | **随机节奏**（托管定时器 1s tick 按概率触发）：全屏闪光（双闪 keyframes）+ 约 1/3 概率随机位置雷光轮廓（clip-path 锯齿，~160ms） |
| 彩虹 | 白天 + 弱降水 + 云量不高 | 6 条同心弧（色相由 `sun` 色板派生），淡入淡出 |
| 底部压暗层 | 全部 | 保证文字可读（token 色，非场景色） |

**实时联动**：雨强取 `current.precipitation` 与未来 1h `minutely_15` 峰值的较大者
（外面下大 → 卡片里跟着下大；雨停 → 逐渐收）；强度分 3 档（`data-rain="1|2|3"`）。

**性能与无障碍**：
- 全部动画只动 `transform / opacity / background-position`，无 `filter` / `backdrop-filter` / `mix-blend-mode`；
- 动画全是 CSS → SDK 的 `document.getAnimations()` 预算管理自动生效（遮挡 / `saver` 档自动暂停）；
- `prefers-reduced-motion`（媒体查询）与 `ctx.appearance.reducedMotion`（类）双保险全关；
- `saver` 档降层（只留天空 + 一种降水层）、禁闪电；`highContrast` 藏全部装饰层只留信息；
- DOM 预算：场景 ~16 节点 + 内容 ~160 节点 ≈ 180（42 §六 ≤200）。

## 三、颜色与尺寸合规（门禁红线的走法）

- **场景色唯一来源 = manifest `theme.providers`**（14 个色项：sky-day / sky-dusk / sky-night /
  sky-overcast / sky-rain / sky-snow / sky-storm / sun / moon / cloud / rain / snow / fog / bolt，
  `accent` + `accentTo` = 渐变两端）。JS 从 `ctx.theme` 读色、拼内联样式；
  **透明度变体 = hex 后缀拼两位 alpha**（`accent + "55"`，源码里不出现任何颜色字面量）。
- 插件 CSS 里 `var(--x)` **只能引用 `tokens.css` 已有 token**（`tools/check-design.py` 会查），
  所以动态色一律 JS 注入内联样式，style.css 只写结构 / token 色 / keyframes；
- px 只用官方 ramp（0/2/4/6/8/10/12/16/20/24/28/32/36/40/48/52/56），负偏移用 `em/%`（负 px 会被门禁拦）；
- 文字全 token（`--text-*` / `--font-size-*`），读数 `tabular-nums`。

## 四、信息布局（2×2 完整面板，高度随内容）

```
[多地点概览条]   每地点 = 名称 + 温度 + 小图标（常驻可见，不藏交互后）；点选切换（解锁时）
[实况区]        大温度 + 天气描述 + 体感 + ↑最高/↓最低 + 风（风向箭头 + 级）+ 湿度（场景动画铺底）
[24h 逐时]      时 + 小图标 + 温度 + 降水概率条（宽度不足自动收成 12 档）
[7 天预报]      周几 + 图标 + 最高/最低 + 降水概率 + 全周温区条
[详情格]        AQI / PM2.5 / UV / 露点 / 气压 / 能见度 / 云量 / 阵风 / 日出 / 日落 / 月相（按优先级截断）
[脚注]          更新于 x 分钟前
```

降级链（容器越窄 / 越矮越先丢次要的）：详情格截断 → 逐时条 → 7 天 → 概览条 → 只剩温度 + 描述。
`onSizeChanged` 传高度 → `.h-sm` / `.h-xs`（自由布局手压高度时生效）；
宽度靠 `@container` 断点（em）。缺数据一律显「—」不写 0。

## 五、验证清单（2026-12-16 已跑）

- 门禁：`python tools/check-plugins.py`、`python tools/check-design.py`、`node --check plugins/weather/index.js` ✓
- 全量：`tools\check.ps1` ✓（编译 / .NET 单测 / 格式 / 前端单测 / JS 语法 / 架构预算 / 主题产物 / 双门禁 / 链接）
- **渲染回归测试**：`node --test tests/frontend/weather-plugin.test.mjs`（假 DOM + 真实 API 形状 fixture，
  钉住主路径 / 多地点 / 单位换算 / 错误态 / 闪电随机节奏 / 场景色来源；`--plugins-probe` 的桥只有 `log`，
  覆盖不到「有数据」路径，所以补了这张网）
- 运行时：`ScreenMate.App.exe --plugins-probe` ✓（iframe 隔离链路下注册 + 渲染 + 托管定时器在走；
  探针环境 net.fetch 未注册，天气停在错误态属预期）
- **视觉目检**：fixture 驱动的 harness 页 + 无头 Edge 截图（900 / 420 / 220 / 120 四档宽度），
  逐像素看场景与降级链。这个打法抓出过四个真 bug：`fmtClock` 把 ISO 时间切成「2026-」、
  日/月层没尺寸场成 0×0、雨丝渐变角度 186deg（横条纹）应为 ~96deg、逐时条 26em 边界 24 格挤成一团
  （现为 46/32/24em 三档收 16/12/8 格）。后续改场景/布局建议重跑（harness 可重建）。
- 剩余观察：真机（`--dev-sim` 或接副屏）看动画动起来的观感与性能；天气数据真实链路（自动定位 /
  Photon 区县搜索）首次真机联网验证（v1.22.0 发版增量实测时已验通：IP 定位成都 + open-meteo 200）。

## 六、视觉评审（2026-12-16，对照 [40](40-fluent-design-standard.md) + 六场景截图目检 + 像素采样）

评审打法：harness 六场景（晴日 / 夜雨 / 日雪 / 夜雷暴 / 暮色 / 雾）截图逐张目检 +
对文字区背景做像素采样算对比度（40 §九.1：正文 ≥ 4.5:1、大字 ≥ 3:1）。
实测发现白日场景 meta 行仅 **1.44:1**、地点条 2.28:1、大温度 2.18:1、逐时 2.82:1 —— 全部不达标。
修正结果（修后复测）：地点条 15.5:1、大温度 7.7:1、snow meta 7.6:1、逐时 13:1、详情格 10.9:1。

本轮修正（共 16 项，摘要）：

- **对比度系统性修**：亮系天空色板深化（sky-day / sky-snow / sky-overcast）；scrim 从「单侧下压」改为
 「顶/底双压暗带 + 中段天窗」（天窗只给大字，小字一律压到深底）；地点条加深色底衬；描述升为 20px SemiBold。
- **规范硬线**：焦点环补内环（外圈 `--focus-stroke-width` + 内圈 `--focus-inner`，40 §七）；
 地点条悬停过渡 `--duration-fast` + `--easing-standard`（40 §八）。
- **信息展现**：「↑8° ↓-2°」→「高 8° 低 -2°」（箭头贴数字像乱码）；PM2.5 补 μg/m³；
 逐时首格标「现在」；小时行 aria-label 前 6 项 + 省略（不再 24 项刷屏）；「今天」行 SemiBold（层级靠字重）。
- **质感**：详情格去 emoji 图标（两套图标风格混排，🌫️ 渲染成白方块；天气 emoji 只留在天气语义处）；
 雾码 45/48 图标 🌫️→☁️（Segoe 的雾 emoji 在深底是白矩形）；雪花粒径与透明度减半；雨丝透明度降一档；
 日晕多段衰减 + 面积 22%→17%；雾带透明度降（深底浅雾）；降水概率条 3px 且 <10% 不画；
 文字阴影只留 hero 区（暗带小字带阴影会发虚）；温区条改用专属 `temp-cool` / `temp-warm` 色板（原借用日光/雨丝色语义错位）。

遗留观察：天窗呈横向光带形态（可读作「云缝光」，但与「天空」的联想不强）——如需更强的天空感，
可考虑把天窗扩到 hero 全高并接受大字 3:1 判据（当前 7.7:1 余量很大，有调整空间）。
