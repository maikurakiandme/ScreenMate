#!/usr/bin/env python3
"""设计门禁：把「设计规范」变成可执行的检查（规范见 docs/design/40-fluent-design-standard.md）。

检查三件事：
1. **颜色不许写字面量**：XAML / CSS 里不许出现 #RRGGBB / rgb() / rgba() / hsl()
   （颜色只能来自 token；数据色与品牌色也已经是 token / manifest 里的数据）。
   XAML 里也不许写**颜色名**（`Color="Black"` 这种 —— 旧门禁只抓十六进制，抓不到它）。
2. **尺寸不许跑到官方 ramp 之外**：XAML 的尺寸属性与 CSS 的 px 值，
   要么引用 token（`{DynamicResource …}` / `var(--…)`），要么是官方 ramp 里的值
   （0/2/4/6/8/10/12/16/20/24/28/32/36/40/48/52/56）。
3. **图标码位必须验证过**：manifest 的 `iconGlyph` 必须在
   `tools/design/icon-glyphs.json` 的已渲染验证清单里（豆腐块只有肉眼能发现）。

用法：python tools/check-design.py [--strict]
退出码：0 = 通过；1 = 有违规。
"""

from __future__ import annotations

import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent

# 官方间距 ramp（Fluent 2 layout）+ 0。
RAMP = {0, 2, 4, 6, 8, 10, 12, 16, 20, 24, 28, 32, 36, 40, 48, 52, 56}

# 官方圆角 ramp（Fluent 2 borderRadius*）。
RADIUS_RAMP = {0, 2, 4, 6, 8, 12, 16, 24, 32, 40, 10000}

# 官方描边宽度（strokeWidthThin/Thick/Thicker/Thickest）。
STROKE_RAMP = {0, 1, 2, 3, 4}

# 官方 Windows 字阶字号。
TYPE_RAMP = {12, 14, 18, 20, 28, 40, 68}

# 产物（生成出来的）文件：里面当然有十六进制与数值，不查。
GENERATED = {
    "src/ScreenMate.App/Themes/Tokens.Light.xaml",
    "src/ScreenMate.App/Themes/Tokens.Dark.xaml",
    "src/ScreenMate.App/Themes/Metrics.xaml",
    "src/frontend/css/tokens.css",
}

# 窗口自身的尺寸（Width/Height/Min*/Max*）不是设计体系的间距，不查。
WINDOW_ELEMENT_RE = re.compile(r"^\s*<(Window|ContentDialog)\b")

XAML_SIZE_ATTRS = (
    "Width", "Height", "MinWidth", "MinHeight", "MaxWidth", "MaxHeight",
    "FontSize", "Margin", "Padding", "BorderThickness", "CornerRadius",
)

COLOR_RE = re.compile(r"#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(")

# XAML 里的颜色名（`Color="Black"`）：旧门禁只抓十六进制与 rgb()，颜色名是漏网的。
# 不抓 `Transparent`——它在 WPF 里是「不画背景」的惯用写法，不是主题颜色。
NAMED_COLOR_RE = re.compile(
    r'\b(?:Color|Background|Foreground|BorderBrush|Fill|Stroke)="'
    r'(Black|White|Red|Green|Blue|Gray|Grey|Yellow|Orange|Purple|Pink|Brown|Cyan|Magenta)"'
)

# 允许的颜色名（逐条写明理由；新增要慎重）。
NAMED_COLOR_ALLOW = {
    # 副屏容器窗口是**宿主表面**（内容加载前把整块副屏遮黑，避免白闪），不属于主题 chrome。
    ("src/ScreenMate.App/Windows/ScreenContainerWindow.xaml", "Black"),
}
CSS_PX_RE = re.compile(r"(?<![A-Za-z0-9_.#-])(-?\d+(?:\.\d+)?)px\b")
XAML_ATTR_RE = re.compile(
    r"\b(" + "|".join(XAML_SIZE_ATTRS) + r')="([^"{]*)"'
)


def strip_comments(text: str, kind: str) -> str:
    if kind == "xaml":
        return re.sub(r"<!--.*?-->", "", text, flags=re.S)
    return re.sub(r"/\*.*?\*/", "", text, flags=re.S)


def iter_files():
    for pattern in (
        "src/ScreenMate.App/**/*.xaml",
        "src/frontend/css/*.css",
        "plugins/*/style.css",
        "templates/**/*.css",
    ):
        for path in ROOT.glob(pattern):
            if any(part in {"bin", "obj"} for part in path.parts):
                continue
            yield path


def check_colors(path: pathlib.Path, text: str, problems: list[str]) -> None:
    for i, line in enumerate(text.splitlines(), start=1):
        for match in COLOR_RE.finditer(line):
            problems.append(f"{path.relative_to(ROOT)}:{i} 颜色字面量 `{match.group(0)}`（颜色只能来自 token）")

        if path.suffix == ".xaml":
            for match in NAMED_COLOR_RE.finditer(line):
                if (path.relative_to(ROOT).as_posix(), match.group(1)) in NAMED_COLOR_ALLOW:
                    continue

                problems.append(
                    f"{path.relative_to(ROOT)}:{i} 颜色名 `{match.group(0)}`（颜色只能来自 token；"
                    "阴影色用 ShadowColor；确需例外就登记到 NAMED_COLOR_ALLOW 并写理由）"
                )


def check_css_numbers(path: pathlib.Path, text: str, problems: list[str]) -> None:
    for i, line in enumerate(text.splitlines(), start=1):
        # var(--x) 里的值是 token 引用，不查。
        stripped = re.sub(r"var\(--[a-z0-9-]+\)", "", line)
        for match in CSS_PX_RE.finditer(stripped):
            value = float(match.group(1))
            if value == int(value) and int(value) in RAMP:
                continue
            problems.append(
                f"{path.relative_to(ROOT)}:{i} 尺寸 {match.group(0)} 不在官方 ramp 上"
                "（用 var(--space-*) / var(--radius-*) 等 token）"
            )


def check_xaml_numbers(path: pathlib.Path, text: str, problems: list[str]) -> None:
    """按「元素」检查（属性可能跨行，所以按标签整体解析）。

    豁免两类：窗口自身的尺寸（Window / ContentDialog 的 Width/Height/Min*/Max*）、
    以及 Min*/Max* 约束（它们是布局约束，不属于间距体系）。
    """
    for match in re.finditer(r"<(\w+)([^>]*?)/?>", text, flags=re.S):
        element, attrs = match.group(1), match.group(2)
        line = text.count("\n", 0, match.start()) + 1

        for attr, raw in XAML_ATTR_RE.findall(attrs):
            value = raw.strip()
            if not value or "{" in value:
                continue  # 资源引用（DynamicResource / StaticResource / 绑定）

            if element in {"Window", "ContentDialog"} and attr in {
                "Width", "Height", "MinWidth", "MinHeight", "MaxWidth", "MaxHeight",
            }:
                continue

            if attr.startswith(("Min", "Max")):
                continue

            allowed = RAMP
            if attr == "CornerRadius":
                allowed = RADIUS_RAMP
            elif attr == "BorderThickness":
                allowed = STROKE_RAMP
            elif attr == "FontSize":
                allowed = TYPE_RAMP

            for num in re.findall(r"-?\d+(?:\.\d+)?", value):
                parsed = float(num)
                if parsed == int(parsed) and int(parsed) in allowed:
                    continue
                problems.append(
                    f"{path.relative_to(ROOT)}:{line} <{element} {attr}=\"{value}\"> 里的 {num} 不在官方 ramp 上"
                    "（用 token 或 ramp 里的值）"
                )


# 运行时由宿主 / 页面注入的 CSS 变量（不在 tokens.css 里）。
RUNTIME_CSS_VARS = {
    "accent-foreground-on-glass",  # 宿主按「玻璃压纯白壁纸」算出来的强调色文字
    "columns",                     # 宿主以 URL 参数传入的网格列数
    "grid-cols", "grid-rows",      # 编辑器网格密度
    "card-backdrop",               # 预烤的模糊壁纸纹理（js/backdrop.js 写入，docs/research/10）
    "card-tint",                   # 智能卡片底色的两色轻渐变（js/card-tint.js 派生，docs/design/45）
    "glass-text-shadow",           # 低不透明度 / 智能底色的文字保护阴影（仪表盘按不透明度写入，docs/design/45）
    "wx-scene-opacity",            # 亮底深字极性时天气场景的衰减系数（js/card-tint.js 写入，docs/design/45）
    "sm-light-color", "sm-light-x", "sm-light-y", "sm-light-strength",  # 光效层写入的每卡光强（js/effects.js）
    # 天气插件按风况注入的场景动画变量（plugins/weather）
    "wx-cloud-dur", "wx-cloud-dir",
    "wx-sky-fade", "wx-sky-end",     # 天气场景在「天空区」（Hero 底边）之前淡出（plugins/weather JS 写入）
    "wx-daylight",                    # 天光弧的日 / 月光色（manifest theme.providers → JS 注入）
    "wx-fog-dur", "wx-fog-dir",
    "wx-rain-k", "wx-sway-x",
    # 天气插件 7 天温标条：全周温区里的起始位置 / 跨度（百分比，JS 写入）
    "wx-day-lo", "wx-day-span",
    # 时间（时钟 + 月历合并）插件的调色板（manifest theme.providers → JS 注入到插件根节点）
    "ck-case", "ck-case-edge", "ck-flap-top", "ck-flap-bottom", "ck-hinge",
    "ck-ink", "ck-ink-muted", "ck-accent", "ck-on-accent",
    "ck-size", "ck-lh", "ck-min-size", "ck-min-lh",
    "ck-min-w-size", "ck-min-w-lh", "ck-min-h-size", "ck-min-h-lh",
    # 时间插件「日期海报」的派生色（在 .ck-poster 里由宿主文字 token + 强调色混出）
    "ck-po-ink", "ck-po-muted", "ck-po-accent", "ck-po-track",
    "cal-paper", "cal-paper-edge", "cal-paper-shade",
    "cal-ink", "cal-ink-muted", "cal-accent", "cal-on-accent",
    "cal-metal", "cal-metal-hi",
    # Token 用量插件的厂商色与语义 tone（manifest theme.providers → JS 注入到每张厂商卡）
    "tu-accent", "tu-accent-to", "tu-tone",
    # 系统监控插件每张仪表卡的强调色（CPU / 内存 / GPU 厂商色，manifest theme.providers → JS 注入）
    "sm-accent",
    # 驾驶舱皮肤表盘的起止值（plugins/sysmon 与 plugins/token-usage 在重绘时写在元素上，驱动指针/弧线补间）
    "sm-o-from", "sm-o-to", "sm-a-from", "sm-a-to",
    "tu-o-from", "tu-o-to", "tu-a-from", "tu-a-to",
    "tu-dial-accent",              # 驾驶舱皮肤燃料表盘当前色调（正常冷色 / 将尽警告 / 告急危险）
}


def check_css_variables(path: pathlib.Path, text: str, known: set[str], problems: list[str]) -> None:
    """CSS 里引用的 var(--x) 必须在 tokens.css 里存在（或在运行时注入清单里）。

    回归：token 改名（--space-1 → --space-4、--radius-md → --radius-medium、--stroke-control → --stroke-default）
    之后，漏改的引用会**静默失效**（CSS 变量不存在 = 该属性被忽略），肉眼很难发现。
    """
    for i, line in enumerate(text.splitlines(), start=1):
        for name in re.findall(r"var\(--([a-z0-9-]+)", line):
            if name in known or name in RUNTIME_CSS_VARS:
                continue
            problems.append(f"{path.relative_to(ROOT)}:{i} 引用了不存在的 CSS 变量 --{name}（token 改名后漏改？）")


def load_known_css_variables() -> set[str]:
    tokens = (ROOT / "src/frontend/css/tokens.css").read_text(encoding="utf-8")
    return set(re.findall(r"--([a-z0-9-]+)\s*:", tokens))


def check_wpf_circular_radius(path: pathlib.Path, text: str, problems: list[str]) -> None:
    """WPF 的 Border 不许用 RadiusCircular（10000）。

    回归（2026-12-10 真机目检）：官方 `borderRadiusCircular` 在浏览器里会夹到半高，
    但 WPF 按 10000 的半径画弧 → 开关轨道变成**椭圆**。药丸 / 正圆改用「半高」资源
    （`ToggleTrackCorner` / `ToggleThumbCorner`，由度量 token 派生）。
    """
    for i, line in enumerate(text.splitlines(), start=1):
        if "RadiusCircular" in line:
            problems.append(
                f"{path.relative_to(ROOT)}:{i} WPF 侧不能用 RadiusCircular（会画成椭圆）；"
                "药丸 / 正圆用半高圆角资源"
            )


def check_glyphs(problems: list[str]) -> None:
    allow_path = ROOT / "tools" / "design" / "icon-glyphs.json"
    verified: set[str] = set()
    if allow_path.exists():
        verified = {g.upper() for g in json.loads(allow_path.read_text(encoding="utf-8")).get("verified", [])}

    manifests = list(ROOT.glob("plugins/*/manifest.json")) \
        + list(ROOT.glob("templates/**/manifest.json"))

    for path in manifests:
        try:
            data = json.loads(path.read_text(encoding="utf-8"))
        except json.JSONDecodeError as exc:
            problems.append(f"{path.relative_to(ROOT)} manifest 不是合法 JSON：{exc}")
            continue

        glyph = data.get("iconGlyph")
        if glyph is None:
            continue

        if not re.fullmatch(r"[0-9a-fA-F]{4}", str(glyph)):
            problems.append(f"{path.relative_to(ROOT)} iconGlyph={glyph!r} 必须是四位十六进制码位")
            continue

        if str(glyph).upper() not in verified:
            problems.append(
                f"{path.relative_to(ROOT)} iconGlyph={glyph} 不在已渲染验证清单里"
                "（先渲染成图片肉眼确认不是豆腐块，再登记到 tools/design/icon-glyphs.json）"
            )


def main() -> int:
    problems: list[str] = []
    known_css_vars = load_known_css_variables()

    for path in iter_files():
        relative = path.relative_to(ROOT).as_posix()
        if relative in GENERATED:
            continue
        kind = "xaml" if path.suffix == ".xaml" else "css"
        text = strip_comments(path.read_text(encoding="utf-8"), kind)
        check_colors(path, text, problems)
        if kind == "css":
            check_css_numbers(path, text, problems)
            if relative != "src/frontend/css/tokens.css":
                check_css_variables(path, text, known_css_vars, problems)
        else:
            check_xaml_numbers(path, text, problems)
            check_wpf_circular_radius(path, text, problems)

    check_glyphs(problems)

    if problems:
        print(f"设计门禁：{len(problems)} 处违规")
        for problem in problems:
            print(f"  - {problem}")
        return 1

    print("设计门禁：通过（颜色 / 颜色名 / 尺寸 / CSS 变量 / 图标码位）。")
    return 0


if __name__ == "__main__":
    sys.exit(main())
