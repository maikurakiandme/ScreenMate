"""创建 GitHub Release 并上传附件（凭据从 git credential manager 取，全程不落盘、不回显）。

用法：python tools/publish_github_release.py --version 1.2.0 --notes <md文件> --assets <文件...>
"""
import argparse
import base64
import json
import os
import subprocess
import sys
import time
import urllib.error
import urllib.request

REPO = "maikurakiandme/ScreenMate"
API = f"https://api.github.com/repos/{REPO}"


def credential():
    """从 git credential manager 取 GitHub 凭据（只留内存）。"""
    out = subprocess.run(
        ["git", "credential", "fill"],
        input="protocol=https\nhost=github.com\n\n",
        capture_output=True,
        text=True,
        check=True,
    ).stdout
    user = password = ""
    for line in out.splitlines():
        if line.startswith("username="):
            user = line[len("username="):]
        elif line.startswith("password="):
            password = line[len("password="):]
    if not password:
        raise SystemExit("取不到 GitHub 凭据")
    return user, password


def request(method, url, token, data=None, headers=None, retries=6, allow_404=False):
    """带重试的 HTTP 请求（网络到 github.com 时通时不通）。"""
    last = None
    for attempt in range(retries):
        req = urllib.request.Request(url, data=data, method=method)
        req.add_header("Authorization", f"Bearer {token}")
        req.add_header("User-Agent", "screenmate-release")
        req.add_header("Accept", "application/vnd.github+json")
        for k, v in (headers or {}).items():
            req.add_header(k, v)
        try:
            with urllib.request.urlopen(req, timeout=300) as resp:
                body = resp.read()
                return json.loads(body) if body else {}
        except urllib.error.HTTPError as e:
            if e.code == 404 and allow_404:
                return {}
            detail = e.read().decode("utf-8", "replace")
            raise SystemExit(f"{method} {url} -> HTTP {e.code}\n{detail[:800]}")
        except Exception as e:  # 网络抖动
            last = e
            wait = min(2 ** attempt, 20)
            print(f"  ... {type(e).__name__}: {e} → {wait}s 后重试", flush=True)
            time.sleep(wait)
    raise SystemExit(f"{method} {url} 失败：{last}")


def upload(release_id, path, token):
    name = os.path.basename(path)
    size = os.path.getsize(path)
    url = f"https://uploads.github.com/repos/{REPO}/releases/{release_id}/assets?name={name}"
    started = time.time()
    with open(path, "rb") as fh:
        data = fh.read()
    request(
        "POST",
        url,
        token,
        data=data,
        headers={"Content-Type": "application/octet-stream"},
    )
    took = time.time() - started
    print(f"  [OK] {name}  ({size/1024/1024:.1f} MB, {took:.0f}s)", flush=True)


def verify(version):
    """只校验：按 tag 能查到 Release，且 URL 是 /releases/tag/v<版本>（不是 untagged-xxxx）。

    坑①（docs/design/30）：tag 推晚了 / 删过远端 tag 再重推 → Release 的 html_url 会变成
    .../releases/tag/untagged-cb5b5635... → 客户端按 tag 查索引 404 → 所有人都更新不到。
    这一步就是把这个坑变成「发版脚本会红」，而不是「用户更新不到」。
    """
    _, token = credential()
    tag = f"v{version}"
    release = request("GET", f"{API}/releases/tags/{tag}", token, allow_404=True)
    if not release.get("id"):
        raise SystemExit(f"按 tag 查不到 Release：{tag}（可能 tag 还没推上去）")

    url = release.get("html_url", "")
    assets = [a["name"] for a in release.get("assets", [])]
    print(f"Release {tag}：")
    print(f"  {url}")
    for name in assets:
        print(f"    {name}")

    problems = []
    if f"/releases/tag/{tag}" not in url:
        problems.append(f"html_url 不是按 tag 的（untagged？）→ 客户端会 404：{url}")
    required = [
        f"ScreenMate-{version}-win-x64-Setup.exe",
        f"ScreenMate-{version}-win-x64-full.nupkg",
        "releases.win-x64.json",
    ]
    for name in required:
        if name not in assets:
            problems.append(f"缺附件：{name}")

    if problems:
        for p in problems:
            print(f"  [问题] {p}")
        raise SystemExit("Release 校验未通过（修法见 docs/design/30-release-process.md）")

    print("  [OK] Release 可按 tag 访问，三件套齐全。")


def update_notes(version, notes_path):
    """只更新已有 Release 的正文（不碰附件）。

    发版说明是**对外正式文本**（见 docs/releases/README.md「文本标准」）——
    文案审核修订后，要能同步到 GitHub Release 页面，不必重发版本。
    """
    _, token = credential()
    tag = f"v{version}"
    release = request("GET", f"{API}/releases/tags/{tag}", token, allow_404=True)
    if not release.get("id"):
        raise SystemExit(f"按 tag 查不到 Release：{tag}（--update-notes 只能改已发布的）")

    notes = open(notes_path, encoding="utf-8").read()
    payload = json.dumps({"body": notes}).encode("utf-8")
    request("PATCH", f"{API}/releases/{release['id']}", token, data=payload,
            headers={"Content-Type": "application/json"})
    print(f"Release {tag} 正文已更新：{release['html_url']}")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--version", required=True)
    ap.add_argument("--title", default=None)
    ap.add_argument("--notes")
    ap.add_argument("--assets", nargs="+")
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--verify", action="store_true",
                    help="只校验已发布的 Release（不创建、不上传）")
    ap.add_argument("--update-notes", action="store_true",
                    help="只更新已有 Release 的正文（文案修订后用；不碰附件）")
    args = ap.parse_args()

    if args.verify:
        verify(args.version)
        return

    if args.update_notes:
        if not args.notes:
            raise SystemExit("--update-notes 需要 --notes <md文件>")
        update_notes(args.version, args.notes)
        return

    if not args.notes or not args.assets:
        raise SystemExit("--notes 与 --assets 是必填（除非用 --verify）")

    user, token = credential()
    tag = f"v{args.version}"
    title = args.title or f"ScreenMate v{args.version}"
    notes = open(args.notes, encoding="utf-8").read()

    # 已有同名 release 就复用（避免重复发布）
    existing = request("GET", f"{API}/releases/tags/{tag}", token, allow_404=True)
    if existing.get("id"):
        release = existing
        print(f"release {tag} 已存在（id={release['id']}），复用。")
    else:
        if args.dry_run:
            print(f"[dry-run] 将创建 release {tag}，附件 {args.assets}")
            return
        payload = json.dumps({
            "tag_name": tag,
            "name": title,
            "body": notes,
            "draft": False,
            "prerelease": False,
            "target_commitish": "main",
        }).encode("utf-8")
        release = request("POST", f"{API}/releases", token, data=payload,
                          headers={"Content-Type": "application/json"})
        print(f"release {tag} 已创建（id={release['id']}）。")

    if args.dry_run:
        return

    have = {a["name"] for a in release.get("assets", [])}
    for path in args.assets:
        name = os.path.basename(path)
        if name in have:
            print(f"  [skip] {name} already uploaded", flush=True)
            continue
        upload(release["id"], path, token)

    final = request("GET", f"{API}/releases/tags/{tag}", token)
    print("\n发布完成：")
    print(f"  {final['html_url']}")
    for a in final["assets"]:
        print(f"    {a['name']}  ({a['size']/1024/1024:.1f} MB)")


if __name__ == "__main__":
    main()
