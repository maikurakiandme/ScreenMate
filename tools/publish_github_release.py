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


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--version", required=True)
    ap.add_argument("--title", default=None)
    ap.add_argument("--notes", required=True)
    ap.add_argument("--assets", nargs="+", required=True)
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()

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
