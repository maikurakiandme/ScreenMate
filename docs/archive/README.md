# 归档文档

> 这里放**已被取代**的方案与决策历史（2026-12-03 从 `docs/design/` 移入）。
>
> **为什么留着**：这些文档记录了「哪些路走不通、为什么不通」，避免以后重走一遍。
> **为什么移走**：留在 `docs/design/` 里会被当成现行结论照着实现 —— v1.7.1→v1.9.0 期间，
> 「托盘浮窗」的文档就在设计目录里待着，而它的实现已经被删了。
>
> 现行文档索引见 [docs/README.md](../README.md)。

## 清单

| 文档 | 状态 | 现行替代 |
|---|---|---|
| [17 接缝区软件光标](17-cursor-seam-software-cursor.md) | 已退役 | [21 接缝裁剪光标](../design/21-seam-clipped-cursor.md) |
| [18 输入代理 + 全程自绘光标](18-mouse-input-proxy.md) | 备选档案 | 同上（只有 21 真机验证失败且坚持边缘完全可达时才重启） |
| [20 光标跨屏碎片战报](20-cursor-spill-battle-report.md) | 8 连败战报 | [21 接缝裁剪光标](../design/21-seam-clipped-cursor.md) |
| [24 托盘用量浮窗（自绘）](24-tray-usage-popup.md) | 已被 25 → 29 取代 | [29 托盘信息区回退到系统 tooltip](../design/29-tray-tooltip-fallback.md) |
| [25 托盘信息区（宿主所有 · 双通道）](25-tray-info-panel.md) | **内容层仍现行**，自绘渲染层已被 29 取代 | [29](../design/29-tray-tooltip-fallback.md) + [02 插件 API](../design/02-plugin-api-v1.md) |
| [27 托盘悬停：浮窗不出现 / 系统卡顿 / 崩溃](27-tray-hover-freeze-and-crash.md) | 自绘部分已被 29 取代；**WinForms 异常逃逸的坑仍现行** | [29](../design/29-tray-tooltip-fallback.md)、AGENTS.md「托盘信息区」一节 |
| [07 场景定时自动切换](07-scene-schedule.md) | **已退役（2026-12-11）** | 功能整体删除（用户决定没必要） |
| [16 插件供给侧闭环](16-plugin-supply.md) | **部分退役（2026-12-11）** | 随包示例插件删除；打包工具 / 模板 / 插件目录仍现行 |
| [06 网页壁纸](06-web-wallpaper.md) | **已退役（2026-12-12）** | 网页壁纸功能整体删除；虚拟主机挂素材目录的做法仍有效 |
| [04 视频壁纸解码管线选型](04-video-decode-pipeline.md) | **已退役（2026-12-12）** | 视频壁纸功能整体删除；实测数据留作将来参考 |
| [08 网络壁纸来源选型](08-network-wallpaper-sources.md) | **已被取代（2026-12-18）** | [44 网络壁纸 v2](../design/44-network-wallpaper.md) |
| [11 插件市场：GitHub 当后端](11-plugin-market.md) | **已退役（2026-12-19）** | 插件市场功能整体删除；§六 R8 隔离仍现行（[42 插件规范](../design/42-plugin-standard.md) §三） |

## 归档规则

1. 文档被取代 → **移到本目录**，不要删（决策历史有价值）。
2. 文件头必须写明：⚠️ 已退役 / 已被谁取代 / **哪一部分仍然有效**。
3. 在 [docs/README.md](../README.md) 的状态列标注「历史」。
4. 现行文档里引用归档内容时，链接指向 `../archive/…`，并说明引的是哪部分结论。
