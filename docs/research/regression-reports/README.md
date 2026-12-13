# 真机回归原始报告

> `tools/regression/real-screen-regression.ps1` 每次跑完会**直接**在本目录下落
> `docs/research/regression-reports/<运行日期>/phase-*.md`（断言表：期望 / 实测 / 结论），
> 并自动维护一份当次运行的 `README.md`（每跑完一个阶段追加一行）。
> （2026-12-04 之前报告落在 `.pi/generated-regression/`，要人手动拄过来 —— 忘一次就等于这次回归没记录。）
> 图片等大产物仍然只放 `.pi/`（不入库）。
>
> 汇总与结论见 [docs/research/05-real-screen-regression.md](../05-real-screen-regression.md)。
> **当次运行目录里的 `README.md` 一旦你手改过（去掉自动标记行），脚本就不再动它** —— 手写结论优先。

| 运行日期 | 内容 |
|---|---|
| [2026-11-29](2026-11-29/) | basic / hosted / zorder / interact / hotplug-watch / hotplug-unplug 六阶段全通过（发布 v1.6.0 前） |
| [2026-12-03](2026-12-03/) | v1.9.2 发版前：basic 20 通过 + hosted/zorder/interact 全通过 + GDI 恒定 + 换副屏迁移通过；托盘两项待人工（图标在溢出区）；**发现智能光标边界退化为内缩 46px** |
| [2026-12-10](2026-12-10/) | v1.14.0 发版前：basic 反复复跑四轮全部通过（断言 17 → 20 项） |

> 归档约定：`docs/research/regression-reports/<运行日期>/phase-*.md`，
> 目录名用运行日期（脚本自动建）；同日重跑同一阶段会带时间戳后缀，不覆盖上一份。
