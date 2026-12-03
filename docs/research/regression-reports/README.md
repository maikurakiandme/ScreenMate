# 真机回归原始报告

> `tools/regression/real-screen-regression.ps1` 每次跑完会在 `.pi/generated-regression/`
> 落一组 `phase-*.md`（断言表：期望 / 实测 / 结论）。
> `.pi/` 不进版本库 → **跑完的原始报告要手动归档到这里**，否则清一次 `.pi` 就没了。
>
> 汇总与结论见 [docs/research/05-real-screen-regression.md](../05-real-screen-regression.md)。

| 运行日期 | 内容 |
|---|---|
| [2026-11-29](2026-11-29/) | basic / hosted / zorder / interact / hotplug-watch / hotplug-unplug 六阶段全通过（发布 v1.6.0 前） |
| [2026-12-03](2026-12-03/) | v1.9.2 发版前：basic 20 通过 + hosted/zorder/interact 全通过 + GDI 恒定 + 换副屏迁移通过；托盘两项待人工（图标在溢出区）；**发现智能光标边界退化为内缩 46px** |

> 归档约定：`docs/research/regression-reports/<运行日期>/phase-*.md`，
> 目录名用运行日期；图片/视频等大产物不入库（`.pi/generated-regression/` 里留着即可）。
