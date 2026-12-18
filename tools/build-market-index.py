#!/usr/bin/env python3
"""插件市场索引构建（ScreenMate-Plugins 索引仓库的 CI 用；方案见 docs/research/11-plugin-market.md §二/§三）。

把索引仓库 plugins/<id>/ 下的每个插件目录打成 .ScreenMate 包，并生成客户端要的 index.json：
  1. 目录结构校验（必须有 manifest.json；内置保留 id 不允许出现在市场）；
  2. 打包：manifest.json 在包根，文件清单按相对路径排序 + 固定时间戳（确定性产物，同内容同哈希）；
  3. 计算 sha256 / sizeBytes，按 index 契约写条目（与 docs/research/11 §三 一致）；
     可选 screenshot → screenshotUrl（指回仓库里的截图文件）；
  4. 历史版本合并：读旧 index.json，把旧条目（当前版本 + history）并入新条目的 history（供回滚）；
  5. 校验 blocklist.json（给了 --blocklist 时）。

用法：
  python tools/build-market-index.py \\
      --plugins-dir plugins --out-dir dist \\
      --base-url https://github.com/<org>/ScreenMate-Plugins/releases/download/plugins-latest \\
      --raw-base https://raw.githubusercontent.com/<org>/ScreenMate-Plugins/main \\
      --index-out index.json [--blocklist blocklist.json] [--now 2026-12-16T10:00:00Z]

退出码：0 = 通过；1 = 有违规。
"""

from __future__ import annotations

import datetime
import hashlib
import json
import pathlib
import re
import sys
import zipfile

# 内置插件 id 永久保留（不从市场安装 / 更新，见 docs/design/42 与 research/11 §五）。
# countdown / lamp 已退役（插件目录已删除），但 id 仍保留：旧布局 / 场景 / 设置里可能还有引用，
# 不允许新插件顶替同名 id 接管旧位置。
RESERVED_IDS = {"clock", "calendar", "countdown", "lamp", "sysmon", "weather", "token-usage"}

ID_RE = re.compile(r"^[a-z0-9][a-z0-9._-]{0,63}$")
SEMVER_RE = re.compile(r"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$")
PERMISSIONS = {"time", "system-stats", "net", "tray"}
CATEGORIES = {"time", "calendar", "productivity", "system", "weather", "finance", "media", "ambient", "other"}

SKIP_DIRS = {".git", "node_modules", ".vs", ".vscode", ".idea", "bin", "obj"}
SKIP_FILES = {"thumbs.db", ".ds_store", "desktop.ini"}

PACKAGE_SUFFIX = ".ScreenMate"

# 市场截图（manifest.screenshot，可选，docs/design/42 §二）。
SCREENSHOT_EXTENSIONS = {".png", ".jpg", ".jpeg", ".webp"}
MAX_SCREENSHOT_BYTES = 512 * 1024

# history 最多保留多少个历史版本（够回滚用，不让 index.json 无限长）。
MAX_HISTORY_VERSIONS = 20

DEFAULT_RAW_BASE = "https://raw.githubusercontent.com/maikurakiandme/ScreenMate-Plugins/main"

SAFE_SEGMENT_RE = re.compile(r"^[A-Za-z0-9._-]+$")


def safe_relative_path(value: str) -> bool:
    """插件根内的安全相对路径（禁绝对路径、盘符、反斜杠、..、URL 协议）。"""
    if not isinstance(value, str) or not value.strip() or len(value) > 256:
        return False
    if value.startswith(("/", "\\")) or "\\" in value or ":" in value or "//" in value:
        return False
    return all(part not in (".", "..") and SAFE_SEGMENT_RE.match(part) for part in value.split("/"))


def rel(path: pathlib.Path, root: pathlib.Path) -> str:
    try:
        return path.relative_to(root).as_posix()
    except ValueError:
        return path.as_posix()


def collect_package_files(plugin_dir: pathlib.Path) -> list[tuple[pathlib.Path, str]]:
    files: list[tuple[pathlib.Path, str]] = []
    for path in plugin_dir.rglob("*"):
        if not path.is_file():
            continue
        relative = path.relative_to(plugin_dir).as_posix()
        parts = relative.split("/")
        if any(part.lower() in SKIP_DIRS for part in parts[:-1]):
            continue
        if path.name.lower() in SKIP_FILES:
            continue
        if path.name.endswith(".tmp") or path.name.endswith("~"):
            continue
        files.append((path, relative))
    files.sort(key=lambda item: item[1])
    return files


def load_manifest(plugin_dir: pathlib.Path, problems: list[str]) -> dict | None:
    manifest_path = plugin_dir / "manifest.json"
    if not manifest_path.is_file():
        problems.append(f"{rel(plugin_dir, plugin_dir.parent)}: 缺少 manifest.json")
        return None
    try:
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    except Exception as exc:  # noqa: BLE001
        problems.append(f"{rel(manifest_path, plugin_dir.parent)}: manifest.json 不是合法 JSON：{exc}")
        return None
    if not isinstance(manifest, dict):
        problems.append(f"{rel(manifest_path, plugin_dir.parent)}: manifest.json 必须是 JSON 对象")
        return None
    return manifest


def validate_manifest(manifest: dict, plugin_dir: pathlib.Path, problems: list[str]) -> bool:
    label = rel(plugin_dir, plugin_dir.parent)
    ok = True

    plugin_id = manifest.get("id")
    if not isinstance(plugin_id, str) or not ID_RE.match(plugin_id):
        problems.append(f"{label}: manifest.id 非法：{plugin_id!r}")
        ok = False
    elif plugin_id in RESERVED_IDS:
        problems.append(f"{label}: {plugin_id} 是内置插件保留 id，不能进市场（请换一个 id）")
        ok = False

    version = manifest.get("version")
    if not isinstance(version, str) or not SEMVER_RE.match(version):
        problems.append(f"{label}: manifest.version 不是严格的语义化版本：{version!r}")
        ok = False

    if manifest.get("apiVersion") != 1:
        problems.append(f"{label}: manifest.apiVersion 必须是 1（当前 {manifest.get('apiVersion')!r}）")
        ok = False

    for field in ("name", "author", "license", "category"):
        if not isinstance(manifest.get(field), str) or not manifest.get(field, "").strip():
            problems.append(f"{label}: 市场插件必须填写 manifest.{field}")
            ok = False

    category = manifest.get("category")
    if isinstance(category, str) and category not in CATEGORIES:
        problems.append(f"{label}: category 不在白名单内：{category}")
        ok = False

    permissions = manifest.get("permissions") or []
    if not isinstance(permissions, list) or any(p not in PERMISSIONS for p in permissions):
        problems.append(f"{label}: permissions 里有不支持的能力：{permissions!r}")
        ok = False

    min_app = manifest.get("minAppVersion")
    if min_app is not None and (not isinstance(min_app, str) or not SEMVER_RE.match(min_app)):
        problems.append(f"{label}: minAppVersion 不是合法的语义化版本：{min_app!r}")
        ok = False

    entry = manifest.get("entry")
    if not isinstance(entry, str) or not entry.strip():
        problems.append(f"{label}: 缺少 manifest.entry")
        ok = False
    elif not (plugin_dir / entry).is_file():
        problems.append(f"{label}: manifest.entry 指向的文件不存在：{entry}")
        ok = False

    style = manifest.get("style")
    if isinstance(style, str) and style and not (plugin_dir / style).is_file():
        problems.append(f"{label}: manifest.style 指向的文件不存在：{style}")
        ok = False

    screenshot = manifest.get("screenshot")
    if screenshot is not None:
        if not safe_relative_path(screenshot):
            problems.append(f"{label}: manifest.screenshot 必须是插件根内的安全相对路径")
            ok = False
        else:
            suffix = pathlib.PurePosixPath(screenshot).suffix.lower()
            screenshot_path = plugin_dir / screenshot
            if suffix not in SCREENSHOT_EXTENSIONS:
                problems.append(f"{label}: screenshot 扩展名不支持：{suffix or '(无)'}（只允许 .png / .jpg / .jpeg / .webp）")
                ok = False
            elif not screenshot_path.is_file():
                problems.append(f"{label}: screenshot 指向的文件不存在：{screenshot}")
                ok = False
            elif screenshot_path.stat().st_size > MAX_SCREENSHOT_BYTES:
                problems.append(f"{label}: screenshot 文件超过上限（{MAX_SCREENSHOT_BYTES // 1024}KB）：{screenshot}")
                ok = False

    return ok


def pack(plugin_dir: pathlib.Path, manifest: dict, out_dir: pathlib.Path) -> tuple[pathlib.Path, str, int]:
    plugin_id = manifest["id"]
    version = manifest["version"]
    out_dir.mkdir(parents=True, exist_ok=True)
    zip_path = out_dir / f"{plugin_id}_plugin-{version}{PACKAGE_SUFFIX}"

    files = collect_package_files(plugin_dir)
    if not files:
        raise ValueError(f"{rel(plugin_dir, plugin_dir.parent)}: 插件目录里没有可打包的文件")

    with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        for path, relative in files:
            # 固定时间戳 + 权限位：同一份内容任何时候打出来的包字节完全一样（sha256 稳定），
            # 否则 CI 重跑时新索引的 sha256 会和 Release 里已传的包对不上。
            info = zipfile.ZipInfo(filename=relative, date_time=(1980, 1, 1, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            archive.writestr(info, path.read_bytes())

    digest = hashlib.sha256(zip_path.read_bytes()).hexdigest()
    return zip_path, digest, zip_path.stat().st_size


def build_entry(
    manifest: dict,
    url: str,
    sha256: str,
    size_bytes: int,
    published_at: str,
    screenshot_url: str | None,
) -> dict:
    size = manifest.get("size") if isinstance(manifest.get("size"), dict) else {}
    entry: dict = {
        "id": manifest["id"],
        "name": manifest["name"],
        "version": manifest["version"],
        "apiVersion": manifest["apiVersion"],
        "description": manifest.get("description", ""),
        "author": manifest["author"],
        "license": manifest["license"],
        "category": manifest["category"],
        "tags": manifest.get("tags", []),
        "permissions": manifest.get("permissions", []),
        "size": {
            "w": int(size.get("w", 1)),
            "h": int(size.get("h", 1)),
        },
        "url": url,
        "sha256": sha256,
        "sizeBytes": size_bytes,
        "publishedAt": published_at,
    }

    if manifest.get("minAppVersion"):
        entry["minAppVersion"] = manifest["minAppVersion"]
    if manifest.get("iconGlyph"):
        entry["iconGlyph"] = manifest["iconGlyph"]
    if screenshot_url:
        entry["screenshotUrl"] = screenshot_url

    return entry


def load_old_history(index_path: pathlib.Path) -> dict[str, list[dict]]:
    """读旧 index.json，汇总每个插件的旧版本记录（旧当前条目 + 旧 history）。"""
    result: dict[str, list[dict]] = {}
    if not index_path.is_file():
        return result

    try:
        old = json.loads(index_path.read_text(encoding="utf-8"))
    except Exception:  # noqa: BLE001
        return result

    if not isinstance(old, dict) or not isinstance(old.get("plugins"), list):
        return result

    def normalize(source: object) -> dict | None:
        if not isinstance(source, dict):
            return None
        if not all(key in source for key in ("version", "url", "sha256", "sizeBytes")):
            return None
        record = {
            "version": source["version"],
            "url": source["url"],
            "sha256": source["sha256"],
            "sizeBytes": source["sizeBytes"],
        }
        if source.get("publishedAt"):
            record["publishedAt"] = source["publishedAt"]
        if source.get("minAppVersion"):
            record["minAppVersion"] = source["minAppVersion"]
        return record

    for entry in old.get("plugins", []):
        if not isinstance(entry, dict) or not isinstance(entry.get("id"), str):
            continue
        records = result.setdefault(entry["id"], [])
        current = normalize(entry)
        if current is not None:
            records.append(current)
        history = entry.get("history")
        if isinstance(history, list):
            for item in history:
                record = normalize(item)
                if record is not None:
                    records.append(record)

    return result


def semver_sort_key(version: str) -> tuple:
    """粗粒度 semver 排序键（降序用）：主干三段的负值；预发布排在同等正式版后。"""
    core = version.split("-")[0].split("+")[0]
    parts: list[int] = []
    for part in core.split("."):
        try:
            parts.append(int(part))
        except ValueError:
            parts.append(0)
    while len(parts) < 3:
        parts.append(0)
    return (-parts[0], -parts[1], -parts[2], 1 if "-" in version else 0)


def merge_history(entry: dict, old_records: list[dict]) -> None:
    """把旧 index 的旧版本记录并入新条目的 history（去掉当前版本、按版本降序、截断）。"""
    current_version = entry["version"]
    seen = {current_version}
    merged: list[dict] = []
    for record in old_records:
        version = record.get("version")
        if not isinstance(version, str) or version in seen:
            continue
        seen.add(version)
        merged.append(record)

    merged.sort(key=lambda item: semver_sort_key(str(item.get("version", ""))))
    if merged:
        entry["history"] = merged[:MAX_HISTORY_VERSIONS]


def validate_blocklist(path: pathlib.Path, problems: list[str]) -> None:
    label = rel(path, path.parent.parent)
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except Exception as exc:  # noqa: BLE001
        problems.append(f"{label}: 不是合法 JSON：{exc}")
        return

    if not isinstance(data, dict):
        problems.append(f"{label}: 必须是 JSON 对象")
        return

    if "schemaVersion" in data and data.get("schemaVersion") != 1:
        problems.append(f"{label}: schemaVersion 必须是 1")
    blocked = data.get("blocked")
    if not isinstance(blocked, list):
        problems.append(f"{label}: 缺少 blocked 数组")
        return

    for index, item in enumerate(blocked):
        if not isinstance(item, dict):
            problems.append(f"{label}: blocked[{index}] 不是对象")
            continue
        plugin_id = item.get("id")
        if not isinstance(plugin_id, str) or not ID_RE.match(plugin_id):
            problems.append(f"{label}: blocked[{index}] 的 id 非法：{plugin_id!r}")
        version = item.get("version")
        if version is not None and (not isinstance(version, str) or not SEMVER_RE.match(version)):
            problems.append(f"{label}: blocked[{index}] 的 version 不是语义化版本：{version!r}")


def parse_args(argv: list[str]) -> dict[str, str | None] | None:
    flags = {"--plugins-dir", "--out-dir", "--base-url", "--raw-base", "--index-out", "--blocklist", "--now"}
    parsed: dict[str, str | None] = {flag: None for flag in flags}
    index = 0
    while index < len(argv):
        arg = argv[index]
        if arg not in flags:
            print(f"未知参数：{arg}")
            return None
        if index + 1 >= len(argv):
            print(f"{arg} 缺少取值")
            return None
        parsed[arg] = argv[index + 1]
        index += 2

    for required in ("--plugins-dir", "--out-dir", "--base-url", "--index-out"):
        if not parsed[required]:
            print(f"缺少必填参数：{required}")
            return None

    return parsed


def main(argv: list[str]) -> int:
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:  # noqa: BLE001
        pass

    args = parse_args(argv)
    if args is None:
        print(
            "用法：python tools/build-market-index.py --plugins-dir <目录> --out-dir <目录> "
            "--base-url <Release 资产基地址> --index-out <index.json 路径> [--blocklist <路径>] [--now <ISO 时间>]"
        )
        return 1

    plugins_root = pathlib.Path(args["--plugins-dir"]).resolve()
    out_dir = pathlib.Path(args["--out-dir"]).resolve()
    base_url = args["--base-url"].rstrip("/")
    raw_base = (args["--raw-base"] or DEFAULT_RAW_BASE).rstrip("/")
    index_out = pathlib.Path(args["--index-out"]).resolve()
    now = args["--now"] or datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    old_history = load_old_history(index_out)

    problems: list[str] = []

    if not plugins_root.is_dir():
        print(f"找不到插件目录：{plugins_root}")
        return 1

    if args["--blocklist"]:
        blocklist_path = pathlib.Path(args["--blocklist"]).resolve()
        if not blocklist_path.is_file():
            problems.append(f"找不到下架名单：{blocklist_path}")
        else:
            validate_blocklist(blocklist_path, problems)

    entries: list[dict] = []
    seen_ids: set[str] = set()

    for plugin_dir in sorted(p for p in plugins_root.iterdir() if p.is_dir()):
        if plugin_dir.name.startswith("."):
            continue
        manifest = load_manifest(plugin_dir, problems)
        if manifest is None:
            continue
        if not validate_manifest(manifest, plugin_dir, problems):
            continue

        plugin_id = manifest["id"]
        if plugin_id in seen_ids:
            problems.append(f"{rel(plugin_dir, plugins_root.parent)}: 插件 id 重复：{plugin_id}")
            continue
        seen_ids.add(plugin_id)

        try:
            zip_path, sha256, size_bytes = pack(plugin_dir, manifest, out_dir)
        except Exception as exc:  # noqa: BLE001
            problems.append(f"{plugin_id}: 打包失败：{exc}")
            continue

        screenshot_url = (
            f"{raw_base}/plugins/{plugin_id}/{manifest['screenshot']}" if manifest.get("screenshot") else None
        )
        entry = build_entry(
            manifest,
            url=f"{base_url}/{zip_path.name}",
            sha256=sha256,
            size_bytes=size_bytes,
            published_at=now,
            screenshot_url=screenshot_url,
        )
        merge_history(entry, old_history.get(plugin_id, []))
        entries.append(entry)
        print(f"已打包：{zip_path.name}（{size_bytes} 字节，sha256 {sha256[:12]}…）")

    if problems:
        for problem in problems:
            print(f"  {problem}")
        print(f"市场索引构建失败：{len(problems)} 处问题")
        return 1

    entries.sort(key=lambda item: item["id"])
    index_doc = {
        "schemaVersion": 1,
        "generatedAt": now,
        "plugins": entries,
    }
    index_out.write_text(json.dumps(index_doc, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"已生成索引：{index_out}（{len(entries)} 个插件）")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
