#!/usr/bin/env python3
"""插件规范门禁（规范见 docs/design/42-plugin-standard.md）。

检查仓库内插件（plugins/*）与模板（templates/*）：
1. manifest 必填元信息与字段格式（id / 版本 / 分类 / 权限 / 尺寸 / 设置 / 密钥 / 主题）；
2. 图标码位必须登记在 tools/design/icon-glyphs.json（与 check-design.py 同一份清单）；
3. 插件脚本的静态规则：IIFE 包裹、ScreenMate.register、禁用 Web API 清单、JS 里不写颜色字面量；
4. 插件样式：需要动效时必须带 prefers-reduced-motion；禁止 backdrop-filter / mix-blend-mode；
5. 插件目录内不许出现可执行文件类型。

用法：python tools/check-plugins.py
退出码：0 = 通过；1 = 有违规。
"""

from __future__ import annotations

import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent

PERMISSIONS = {"time", "system-stats", "net", "tray"}
CATEGORIES = {"time", "calendar", "productivity", "system", "weather", "finance", "media", "ambient", "other"}
SETTING_TYPES = {"boolean", "string", "number", "select", "places"}
MAX_SETTING_DESCRIPTION = 200
MAX_OPTION_LABEL = 40
MAX_PLACE_ITEMS = 8
MAX_PLACE_NAME = 40
MAX_PLACE_REGION = 60

ID_RE = re.compile(r"^[a-z0-9][a-z0-9._-]{0,63}$")
SETTING_KEY_RE = re.compile(r"^[A-Za-z][A-Za-z0-9_-]{0,31}$")
SEMVER_RE = re.compile(r"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$")
HOST_RE = re.compile(r"^[A-Za-z0-9][A-Za-z0-9.-]{0,252}$")
HEX_COLOR_RE = re.compile(r"^#[0-9A-Fa-f]{6}$")
REL_PATH_RE = re.compile(r"^[A-Za-z0-9._-]+(/[A-Za-z0-9._-]+)*$")

FORBIDDEN_EXTENSIONS = {
    ".exe", ".dll", ".com", ".scr", ".msi", ".sys", ".drv", ".cpl",
    ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".hta", ".lnk", ".reg",
}

# 市场截图（manifest.screenshot，可选，docs/design/42 §二）。
SCREENSHOT_EXTENSIONS = {".png", ".jpg", ".jpeg", ".webp"}
MAX_SCREENSHOT_BYTES = 512 * 1024

# 插件 JS 里禁止出现的东西（规范 42 §安全）：字符串里出现不算（注释与字符串会先被剥离/掩码）。
JS_FORBIDDEN = [
    (r"(?<![\w.])setInterval\s*\(", "裸 setInterval —— 用托管定时器 ctx.setInterval"),
    (r"(?<![\w.])fetch\s*\(", "裸 fetch —— 走 ctx.bridge.call(\"net.fetch\", …)"),
    (r"\blocalStorage\b", "localStorage 是全插件共享的 —— 用 ctx.storage"),
    (r"\bsessionStorage\b", "sessionStorage 不可控 —— 用 ctx.storage"),
    (r"\bdocument\.cookie\b", "禁止读写 document.cookie"),
    (r"\bXMLHttpRequest\b", "禁止直接 XHR —— 走 net.fetch"),
    (r"\bWebSocket\b", "禁止直接 WebSocket"),
    (r"\bsendBeacon\b", "禁止 sendBeacon"),
    (r"\bwindow\.open\s*\(", "禁止 window.open"),
    (r"\bdocument\.write\s*\(", "禁止 document.write"),
    (r"(?<![\w.])eval\s*\(", "禁止 eval"),
    (r"\bnew\s+Function\b", "禁止 new Function"),
    (r"\bimport\s*\(", "禁止动态 import"),
    (r"\bwindow\.ScreenMate\b", "不要直接访问全局 ScreenMate（用 ctx.*；身份/权限靠 ctx 的桥）"),
    (r"\bScreenMate\.(bridge|on|off)\b", "不要绕过 ctx 调全局桥 / 事件（用 ctx.bridge 等）"),
]

JS_COLOR_RE = re.compile(r"#[0-9A-Fa-f]{3,8}\b|\brgba?\(|\bhsla?\(")


def scan_js(source: str, mask_strings: bool = False) -> str:
    """扫描 JS：去掉注释；mask_strings=True 时把字符串/正则内容抹成空格（保留换行与引号）。

    支持字符串（' " `）、行/块注释、正则字面量（用「前一个有效字符」启发式区分除号）。
    插件里不写复杂语法，这个扫描器只服务于门禁的静态检查，不做完整解析。
    """
    out: list[str] = []
    i = 0
    n = len(source)
    state = "code"  # code | line | block | sq | dq | tpl | regex
    regex_class = False
    prev_sig = ""
    regex_prev_ok = set("(,=:[!&|?;{}")

    def blank(ch: str) -> str:
        return "\n" if ch == "\n" else " "

    while i < n:
        ch = source[i]
        nxt = source[i + 1] if i + 1 < n else ""

        if state == "code":
            if ch == "/" and nxt == "/":
                state = "line"
                out.append("  ")
                i += 2
                continue
            if ch == "/" and nxt == "*":
                state = "block"
                out.append("  ")
                i += 2
                continue
            if ch in ("'", '"', "`"):
                state = {"'": "sq", '"': "dq", "`": "tpl"}[ch]
                out.append(ch)
                i += 1
                continue
            if ch == "/" and (prev_sig == "" or prev_sig in regex_prev_ok):
                state = "regex"
                regex_class = False
                out.append("/")
                i += 1
                continue
            out.append(ch)
            if not ch.isspace():
                prev_sig = ch
            i += 1
        elif state == "line":
            if ch == "\n":
                state = "code"
                out.append("\n")
            else:
                out.append(" ")
            i += 1
        elif state == "block":
            if ch == "*" and nxt == "/":
                state = "code"
                out.append("  ")
                i += 2
                continue
            out.append(blank(ch))
            i += 1
        elif state == "regex":
            if ch == "\\" and i + 1 < n:
                out.append("  " if mask_strings else source[i : i + 2])
                i += 2
                continue
            if ch == "[":
                regex_class = True
            elif ch == "]":
                regex_class = False
            elif ch == "/" and not regex_class:
                state = "code"
                out.append("/")
                prev_sig = "/"
                i += 1
                continue
            out.append(blank(ch) if mask_strings else ch)
            i += 1
        else:
            quote = {"sq": "'", "dq": '"', "tpl": "`"}[state]
            if ch == "\\" and i + 1 < n:
                out.append("  " if mask_strings else source[i : i + 2])
                i += 2
                continue
            if ch == quote:
                state = "code"
                out.append(ch)
                prev_sig = quote
            else:
                out.append(blank(ch) if mask_strings else ch)
            i += 1
    return "".join(out)


def strip_js(source: str) -> str:
    return scan_js(source, mask_strings=False)


def strip_strings(source: str) -> str:
    return scan_js(source, mask_strings=True)


def rel(path: pathlib.Path) -> str:
    """给报错用的路径标签：仓库内用相对路径，仓库外的插件目录用绝对路径。"""
    try:
        return path.resolve().relative_to(ROOT).as_posix()
    except ValueError:
        return str(path)


def load_glyphs() -> set[str]:
    path = ROOT / "tools" / "design" / "icon-glyphs.json"
    data = json.loads(path.read_text(encoding="utf-8"))
    return {str(x).upper().replace("U+", "") for x in data.get("verified", [])}


def has_duplicate_keys(pairs):
    seen = set()
    for key, _ in pairs:
        if key in seen:
            raise ValueError(f"JSON 重复键：{key}")
        seen.add(key)
    return dict(pairs)


def is_https_url(value: str) -> bool:
    return isinstance(value, str) and value.startswith("https://") and len(value) > len("https://")


def safe_relative_path(value: str) -> bool:
    if not isinstance(value, str) or not value or len(value) > 256:
        return False
    if value.startswith("/") or "\\" in value or ":" in value or "//" in value:
        return False
    parts = value.split("/")
    return all(p not in (".", "..") and REL_PATH_RE.match(p) for p in parts)


def check_manifest(plugin_dir: pathlib.Path, is_template: bool, glyphs: set[str], problems: list[str]) -> None:
    rel_dir = rel(plugin_dir)
    manifest_path = plugin_dir / "manifest.json"
    if not manifest_path.exists():
        problems.append(f"{rel_dir}: 缺少 manifest.json")
        return

    try:
        raw = manifest_path.read_text(encoding="utf-8")
        manifest = json.loads(raw, object_pairs_hook=has_duplicate_keys)
    except Exception as ex:  # noqa: BLE001
        problems.append(f"{rel_dir}/manifest.json: 解析失败：{ex}")
        return

    if not isinstance(manifest, dict):
        problems.append(f"{rel_dir}/manifest.json: 必须是 JSON 对象")
        return

    def require(field: str, condition: bool, message: str) -> None:
        if not condition:
            problems.append(f"{rel_dir}/manifest.json: {field} {message}")

    plugin_id = manifest.get("id")
    require("id", isinstance(plugin_id, str) and bool(ID_RE.match(plugin_id)), "必须是小写字母/数字/点/横线/下划线（≤64）")
    if not is_template and isinstance(plugin_id, str) and plugin_id != plugin_dir.name:
        problems.append(f"{rel_dir}: 目录名与 manifest id（{plugin_id}）不一致")

    name = manifest.get("name")
    require("name", isinstance(name, str) and 1 <= len(name.strip()) <= 48, "必须是 1..48 字的字符串")

    description = manifest.get("description")
    require("description", isinstance(description, str) and 4 <= len(description.strip()) <= 120, "必须是 4..120 字的说明")
    author = manifest.get("author")
    require("author", isinstance(author, str) and 1 <= len(author.strip()) <= 64, "必须是 1..64 字的作者/发布者")
    license_value = manifest.get("license")
    require("license", isinstance(license_value, str) and bool(re.match(r"^[A-Za-z0-9.+\-]{1,32}$", license_value)), "必须是许可证标识（如 MIT / Apache-2.0）")

    version = manifest.get("version")
    require("version", isinstance(version, str) and bool(SEMVER_RE.match(version)), "必须是语义化版本（如 1.0.0）")
    require("apiVersion", manifest.get("apiVersion") == 1, "必须是 1")

    entry = manifest.get("entry")
    require("entry", isinstance(entry, str) and safe_relative_path(entry), "必须是插件根内的安全相对路径")
    if isinstance(entry, str) and safe_relative_path(entry) and not (plugin_dir / entry).is_file():
        problems.append(f"{rel_dir}: 入口文件不存在：{entry}")

    style = manifest.get("style")
    if style is not None:
        require("style", isinstance(style, str) and safe_relative_path(style), "必须是插件根内的安全相对路径")
        if isinstance(style, str) and safe_relative_path(style) and not (plugin_dir / style).is_file():
            problems.append(f"{rel_dir}: 样式文件不存在：{style}")

    category = manifest.get("category")
    require("category", isinstance(category, str) and category in CATEGORIES, f"必须是 {' / '.join(sorted(CATEGORIES))} 之一")

    size = manifest.get("size")
    require("size", isinstance(size, dict) and all(isinstance(size.get(k), int) and 1 <= size.get(k) <= 4 for k in ("w", "h")), "必须声明 {w, h}（1..4 的整数）")

    min_size = manifest.get("minSize")
    require("minSize", isinstance(min_size, dict) and all(isinstance(min_size.get(k), int) and 0 < min_size.get(k) <= 2000 for k in ("w", "h")), "必须声明 {w, h}（1..2000 CSS 像素）")

    permissions = manifest.get("permissions")
    if not isinstance(permissions, list) or any(not isinstance(p, str) for p in permissions):
        problems.append(f"{rel_dir}/manifest.json: permissions 必须是字符串数组（没有能力就写 []）")
    else:
        unknown = [p for p in permissions if p not in PERMISSIONS]
        if unknown:
            problems.append(f"{rel_dir}/manifest.json: permissions 含未知能力：{', '.join(unknown)}（支持 {', '.join(sorted(PERMISSIONS))}）")

    icon_glyph = manifest.get("iconGlyph")
    if not isinstance(icon_glyph, str) or not re.match(r"^[0-9A-Fa-f]{4}$", icon_glyph):
        problems.append(f"{rel_dir}/manifest.json: iconGlyph 必须是四位十六进制码位（如 E787）")
    elif icon_glyph.upper() not in glyphs:
        problems.append(f"{rel_dir}/manifest.json: iconGlyph {icon_glyph} 未登记到 tools/design/icon-glyphs.json（必须先渲染验证）")

    homepage = manifest.get("homepage")
    if homepage is not None and not is_https_url(homepage):
        problems.append(f"{rel_dir}/manifest.json: homepage 必须是 https 地址")

    screenshot = manifest.get("screenshot")
    if screenshot is not None:
        if not isinstance(screenshot, str) or not safe_relative_path(screenshot):
            problems.append(f"{rel_dir}/manifest.json: screenshot 必须是插件根内的安全相对路径")
        else:
            suffix = pathlib.Path(screenshot).suffix.lower()
            screenshot_path = plugin_dir / screenshot
            if suffix not in SCREENSHOT_EXTENSIONS:
                problems.append(
                    f"{rel_dir}/manifest.json: screenshot 扩展名不支持：{suffix or '(无)'}（只允许 .png / .jpg / .jpeg / .webp）")
            elif not screenshot_path.is_file():
                problems.append(f"{rel_dir}: screenshot 指向的文件不存在：{screenshot}")
            elif screenshot_path.stat().st_size > MAX_SCREENSHOT_BYTES:
                problems.append(
                    f"{rel_dir}: screenshot 文件超过上限（{MAX_SCREENSHOT_BYTES // 1024}KB）：{screenshot}")

    tags = manifest.get("tags")
    if tags is not None:
        if not isinstance(tags, list) or len(tags) > 8 or any(not isinstance(t, str) or not 1 <= len(t) <= 24 for t in tags):
            problems.append(f"{rel_dir}/manifest.json: tags 必须是最多 8 个、每个 1..24 字的字符串数组")

    min_app = manifest.get("minAppVersion")
    if min_app is not None and not (isinstance(min_app, str) and SEMVER_RE.match(min_app)):
        problems.append(f"{rel_dir}/manifest.json: minAppVersion 必须是语义化版本")

    check_settings(rel_dir, manifest, problems)
    check_secrets(rel_dir, manifest, problems)
    check_theme(rel_dir, manifest, problems)


def check_settings(rel_dir: str, manifest: dict, problems: list[str]) -> None:
    settings = manifest.get("settings")
    if settings is None:
        return
    if not isinstance(settings, list):
        problems.append(f"{rel_dir}/manifest.json: settings 必须是数组")
        return

    seen: set[str] = set()
    for index, item in enumerate(settings):
        where = f"{rel_dir}/manifest.json: settings[{index}]"
        if not isinstance(item, dict):
            problems.append(f"{where} 必须是对象")
            continue
        key = item.get("key")
        if not isinstance(key, str) or not SETTING_KEY_RE.match(key):
            problems.append(f"{where}.key 非法：{key!r}")
            continue
        if key in seen:
            problems.append(f"{where}.key 重复：{key}")
        seen.add(key)

        kind = item.get("type", "string")
        if kind not in SETTING_TYPES:
            problems.append(f"{where}.type 不支持：{kind!r}（支持 {' / '.join(sorted(SETTING_TYPES))}）")
            continue
        if not isinstance(item.get("label"), str) or not item.get("label", "").strip():
            problems.append(f"{where}.label 必须是说明文字")
        if "default" not in item:
            problems.append(f"{where}.default 必须声明")

        description = item.get("description")
        if description is not None:
            if not isinstance(description, str) or not description.strip():
                problems.append(f"{where}.description 必须是说明文字")
            elif len(description.strip()) > MAX_SETTING_DESCRIPTION:
                problems.append(f"{where}.description 过长（≤{MAX_SETTING_DESCRIPTION} 字）")

        default = item.get("default")
        options = item.get("options")
        if kind == "boolean" and not isinstance(default, bool):
            problems.append(f"{where}.default 必须是 true/false")
        elif kind == "number" and (not isinstance(default, (int, float)) or isinstance(default, bool)):
            problems.append(f"{where}.default 必须是数字")
        elif kind == "string" and not isinstance(default, str):
            problems.append(f"{where}.default 必须是字符串")
        elif kind == "select":
            if not isinstance(options, list) or not options or any(not isinstance(o, str) or not o.strip() for o in options):
                problems.append(f"{where}.options 必须是非空字符串数组")
                options = []
            elif len(set(options)) != len(options):
                problems.append(f"{where}.options 不能重复")
            elif default not in options:
                problems.append(f"{where}.default 必须在 options 里")

        option_labels = item.get("optionLabels")
        if option_labels is not None:
            if kind != "select":
                problems.append(f"{where}.optionLabels 只能用于 select")
            elif not isinstance(option_labels, dict):
                problems.append(f"{where}.optionLabels 必须是对象（option → 显示名）")
            else:
                for key_name, label in option_labels.items():
                    if isinstance(options, list) and options and key_name not in options:
                        problems.append(f"{where}.optionLabels 含未知选项：{key_name}")
                    if not isinstance(label, str) or not label.strip():
                        problems.append(f"{where}.optionLabels.{key_name} 必须是非空字符串")
                    elif len(label.strip()) > MAX_OPTION_LABEL:
                        problems.append(f"{where}.optionLabels.{key_name} 过长（≤{MAX_OPTION_LABEL} 字）")

        allow_auto = item.get("allowAuto")
        if allow_auto is not None:
            if kind != "places":
                problems.append(f"{where}.allowAuto 只能用于 places")
            elif not isinstance(allow_auto, bool):
                problems.append(f"{where}.allowAuto 必须是 true/false")
                allow_auto = False
        else:
            allow_auto = False

        if kind == "places":
            check_places_default(where, default, allow_auto, problems)


def is_number(value: object) -> bool:
    return isinstance(value, (int, float)) and not isinstance(value, bool)


def check_places_default(where: str, default: object, allow_auto: bool, problems: list[str]) -> None:
    if not isinstance(default, list):
        problems.append(f"{where}.default 必须是地点条目数组")
        return
    if not 1 <= len(default) <= MAX_PLACE_ITEMS:
        problems.append(f"{where}.default 必须有 1..{MAX_PLACE_ITEMS} 个地点")
        return
    seen_auto = False
    for index, entry in enumerate(default):
        at = f"{where}.default[{index}]"
        if not isinstance(entry, dict):
            problems.append(f"{at} 必须是对象")
            continue
        entry_kind = entry.get("kind")
        if entry_kind == "auto":
            if not allow_auto:
                problems.append(f"{at} 使用了自动定位条目，但没有声明 allowAuto: true")
            elif seen_auto:
                problems.append(f"{at} 最多只能有一个自动定位条目")
            seen_auto = True
            continue
        if entry_kind != "place":
            problems.append(f"{at}.kind 必须是 auto 或 place")
            continue
        name = entry.get("name")
        if not isinstance(name, str) or not name.strip() or len(name.strip()) > MAX_PLACE_NAME:
            problems.append(f"{at}.name 必须是 1..{MAX_PLACE_NAME} 字的字符串")
        region = entry.get("region")
        if region is not None and (not isinstance(region, str) or len(region.strip()) > MAX_PLACE_REGION):
            problems.append(f"{at}.region 必须是不超过 {MAX_PLACE_REGION} 字的字符串")
        lat = entry.get("lat")
        lon = entry.get("lon")
        if not is_number(lat) or not -90 <= lat <= 90:
            problems.append(f"{at}.lat 必须是 -90..90 的数字")
        if not is_number(lon) or not -180 <= lon <= 180:
            problems.append(f"{at}.lon 必须是 -180..180 的数字")


def check_secrets(rel_dir: str, manifest: dict, problems: list[str]) -> None:
    secrets = manifest.get("secrets")
    if secrets is None:
        return
    if not isinstance(secrets, list):
        problems.append(f"{rel_dir}/manifest.json: secrets 必须是数组")
        return

    seen: set[str] = set()
    for index, item in enumerate(secrets):
        where = f"{rel_dir}/manifest.json: secrets[{index}]"
        if not isinstance(item, dict):
            problems.append(f"{where} 必须是对象")
            continue
        key = item.get("key")
        if not isinstance(key, str) or not SETTING_KEY_RE.match(key):
            problems.append(f"{where}.key 非法：{key!r}")
            continue
        if key in seen:
            problems.append(f"{where}.key 重复：{key}")
        seen.add(key)

        description = item.get("description")
        if description is not None and (
            not isinstance(description, str) or not description.strip() or len(description.strip()) > 200
        ):
            problems.append(f"{where}.description 必须是 1..200 字的字符串")

        hosts = item.get("hosts")
        if not isinstance(hosts, list) or not hosts or any(not isinstance(h, str) or not HOST_RE.match(h) for h in hosts):
            problems.append(f"{where}.hosts 必须是非空域名白名单")
            hosts = []

        prefixes = item.get("urlPrefixes")
        if not isinstance(prefixes, list) or not prefixes:
            problems.append(f"{where}.urlPrefixes 必须声明（带密钥请求只能打到明确接口前缀）")
        else:
            for prefix in prefixes:
                if not is_https_url(prefix):
                    problems.append(f"{where}.urlPrefixes 必须是 https 前缀：{prefix!r}")
                    continue
                host = re.sub(r"^https://", "", prefix).split("/", 1)[0].split(":", 1)[0].lower()
                if hosts and host not in {h.lower() for h in hosts}:
                    problems.append(f"{where}.urlPrefixes 必须落在 hosts 白名单里：{prefix}")

        console_urls = item.get("consoleUrls")
        if console_urls is not None:
            if not isinstance(console_urls, list):
                problems.append(f"{where}.consoleUrls 必须是数组")
            else:
                for link in console_urls:
                    if not isinstance(link, dict) or not is_https_url(link.get("url")):
                        problems.append(f"{where}.consoleUrls 的 url 必须是 https 地址")
        if "consoleUrl" in item and not is_https_url(item.get("consoleUrl")):
            problems.append(f"{where}.consoleUrl 必须是 https 地址")
        if "probeUrl" in item and not is_https_url(item.get("probeUrl")):
            problems.append(f"{where}.probeUrl 必须是 https 地址")


def check_theme(rel_dir: str, manifest: dict, problems: list[str]) -> None:
    theme = manifest.get("theme")
    if theme is None:
        return
    providers = theme.get("providers") if isinstance(theme, dict) else None
    if not isinstance(providers, dict) or not providers:
        problems.append(f"{rel_dir}/manifest.json: theme.providers 必须是非空对象")
        return
    for provider_id, value in providers.items():
        where = f"{rel_dir}/manifest.json: theme.providers.{provider_id}"
        if not isinstance(value, dict):
            problems.append(f"{where} 必须是对象")
            continue
        if not isinstance(value.get("name"), str) or not value.get("name", "").strip():
            problems.append(f"{where}.name 必须是非空字符串")
        if not isinstance(value.get("accent"), str) or not HEX_COLOR_RE.match(value.get("accent", "")):
            problems.append(f"{where}.accent 必须是 #RRGGBB")
        if "accentTo" in value and (not isinstance(value.get("accentTo"), str) or not HEX_COLOR_RE.match(value.get("accentTo", ""))):
            problems.append(f"{where}.accentTo 必须是 #RRGGBB")


def check_script(plugin_dir: pathlib.Path, entry: str, problems: list[str]) -> None:
    rel_dir = rel(plugin_dir)
    entry_path = plugin_dir / entry
    if not safe_relative_path(entry) or not entry_path.is_file():
        problems.append(f"{rel_dir}: 缺少入口脚本 {entry}")
        return

    source = entry_path.read_text(encoding="utf-8")
    code = strip_js(source)
    rel_file = f"{rel_dir}/{entry}"

    stripped = code.strip()
    if not re.match(r"^\(function\s*\(\)\s*\{", stripped):
        problems.append(rel_file + ": 脚本必须用 IIFE 包裹：(function () { ... })();")
    if not re.search(r"\}\)\(\);\s*$", stripped):
        problems.append(rel_file + ": 脚本结尾必须是 })();")

    if "ScreenMate.register(" not in code:
        problems.append(f"{rel_file}: 没有调用 ScreenMate.register({...})")

    for pattern, hint in JS_FORBIDDEN:
        match = re.search(pattern, code)
        if match:
            line = code[: match.start()].count("\n") + 1
            problems.append(f"{rel_file}:{line} 禁止 {hint}")

    # 颜色字面量检查**包含字符串**（JS 里写颜色本来就是字符串，如 "#FF6452"）。
    for match in JS_COLOR_RE.finditer(code):
        line = code[: match.start()].count("\n") + 1
        problems.append(
            f"{rel_file}:{line} JS 里出现颜色字面量 `{match.group(0)}`（颜色只能放 CSS token 或 manifest 的 theme.providers）"
        )


def check_css(plugin_dir: pathlib.Path, problems: list[str]) -> None:
    rel_dir = rel(plugin_dir)
    for css_path in sorted(plugin_dir.rglob("*.css")):
        text = css_path.read_text(encoding="utf-8")
        code = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
        rel_file = rel(css_path)
        low = code.lower()

        if re.search(r"\b(transition|animation)\s*:", low) or "@keyframes" in low:
            if "prefers-reduced-motion" not in low:
                problems.append(f"{rel_file}: 使用了 transition / animation，必须带 @media (prefers-reduced-motion: reduce) 关掉动效")

        if "backdrop-filter" in low:
            problems.append(f"{rel_file}: 禁止 backdrop-filter（每卡一次模糊会打满 GPU；玻璃质感由宿主预烤）")
        if "mix-blend-mode" in low:
            problems.append(f"{rel_file}: 禁止 mix-blend-mode（会触发回读，拖慢合成）")
        if "@import" in low:
            problems.append(f"{rel_file}: 禁止 @import 外部样式（样式必须自包含）")
        if re.search(r"url\(\s*['\"]?https?://", low):
            problems.append(f"{rel_file}: 禁止引用外部 URL 资源（资源必须放在插件目录内）")


def check_files(plugin_dir: pathlib.Path, problems: list[str]) -> None:
    rel_dir = rel(plugin_dir)
    for path in plugin_dir.rglob("*"):
        if path.is_file() and path.suffix.lower() in FORBIDDEN_EXTENSIONS:
            problems.append(f"{rel_dir}: 包含禁止的文件类型：{path.relative_to(plugin_dir).as_posix()}")


def main(argv: list[str]) -> int:
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:  # noqa: BLE001
        pass

    glyphs = load_glyphs()
    problems: list[str] = []

    targets: list[tuple[pathlib.Path, bool]] = []
    # --path <目录>：检查任意一个插件目录（打包工具 package-plugin.ps1 用）。
    if "--path" in argv:
        index = argv.index("--path")
        if index + 1 >= len(argv):
            print("用法：python tools/check-plugins.py [--path <插件目录>]")
            return 1
        custom = pathlib.Path(argv[index + 1]).resolve()
        if not custom.is_dir():
            print(f"找不到插件目录：{custom}")
            return 1
        targets.append((custom, True))
    else:
        for path in sorted((ROOT / "plugins").glob("*")):
            if path.is_dir():
                targets.append((path, False))
        for path in sorted((ROOT / "templates").glob("*")):
            if path.is_dir() and (path / "manifest.json").exists():
                targets.append((path, True))

    for plugin_dir, is_template in targets:
        check_manifest(plugin_dir, is_template, glyphs, problems)
        entry = "index.js"
        manifest_path = plugin_dir / "manifest.json"
        if manifest_path.exists():
            try:
                manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
                if isinstance(manifest, dict) and isinstance(manifest.get("entry"), str):
                    entry = manifest["entry"]
            except Exception:  # noqa: BLE001
                pass
        check_script(plugin_dir, entry, problems)
        check_css(plugin_dir, problems)
        check_files(plugin_dir, problems)

    if problems:
        for problem in problems:
            print(f"  {problem}")
        print(f"插件规范门禁失败：{len(problems)} 处问题（规范见 docs/design/42-plugin-standard.md）")
        return 1

    print(f"插件规范门禁通过：检查了 {len(targets)} 个插件目录")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
