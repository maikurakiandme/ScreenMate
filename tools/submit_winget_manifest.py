"""把 winget 清单提交到 microsoft/winget-pkgs（走 GitHub API，不用克隆那个大仓库）。

流程：fork → 建分支 → 用 contents API 写入清单文件 → 建 PR。
凭据取自 git credential manager（不落盘、不回显）。

用法：
    python tools/submit_winget_manifest.py --version 1.2.0 [--dry-run]
"""
import argparse
import base64
import json
import subprocess
import sys
import time
import urllib.error
import urllib.request

UPSTREAM = "microsoft/winget-pkgs"
FORK_OWNER = "maikurakiandme"
API = "https://api.github.com"


def credential():
    out = subprocess.run(
        ["git", "credential", "fill"],
        input="protocol=https\nhost=github.com\n\n",
        capture_output=True, text=True, check=True,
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


def request(method, url, token, data=None, headers=None, retries=6, allow_404=False, allow_202=False):
    last = None
    for attempt in range(retries):
        req = urllib.request.Request(url, data=data, method=method)
        req.add_header("Authorization", f"Bearer {token}")
        req.add_header("User-Agent", "screenmate-winget")
        req.add_header("Accept", "application/vnd.github+json")
        for k, v in (headers or {}).items():
            req.add_header(k, v)
        try:
            with urllib.request.urlopen(req, timeout=180) as resp:
                body = resp.read()
                return json.loads(body) if body else {}
        except urllib.error.HTTPError as e:
            if e.code == 404 and allow_404:
                return {}
            detail = e.read().decode("utf-8", "replace")
            raise SystemExit(f"{method} {url} -> HTTP {e.code}\n{detail[:800]}")
        except Exception as e:
            last = e
            wait = min(2 ** attempt, 20)
            print(f"  ... {type(e).__name__}: {e} -> {wait}s retry", flush=True)
            time.sleep(wait)
    raise SystemExit(f"{method} {url} failed: {last}")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--version", required=True)
    ap.add_argument("--source-dir", default=None, help="清单源目录（默认 tools/winget/manifests/.../<版本>）")
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()

    user, token = credential()
    manifest_dir = args.source_dir or (
        f"tools/winget/manifests/y/Yumees/ScreenMate/{args.version}")

    import os
    files = sorted(f for f in os.listdir(manifest_dir) if f.endswith(".yaml"))
    if not files:
        raise SystemExit(f"{manifest_dir} 里没有 yaml")
    print(f"待提交 {len(files)} 个文件：{files}")

    upstream = request("GET", f"{API}/repos/{UPSTREAM}", token)
    base = upstream["default_branch"]
    print(f"上游默认分支：{base}")

    fork = request("GET", f"{API}/repos/{FORK_OWNER}/winget-pkgs", token, allow_404=True)
    if not fork.get("id"):
        print("fork 不存在，正在创建（仓库很大，可能要几分钟）…", flush=True)
        request("POST", f"{API}/repos/{UPSTREAM}/forks", token,
                data=b"{}", headers={"Content-Type": "application/json"})
        for i in range(60):
            time.sleep(10)
            fork = request("GET", f"{API}/repos/{FORK_OWNER}/winget-pkgs", token, allow_404=True)
            if fork.get("id"):
                print(f"fork 就绪（id={fork['id']}）", flush=True)
                break
            print(f"  …等待 fork（{(i+1)*10}s）", flush=True)
        if not fork.get("id"):
            raise SystemExit("fork 创建失败/超时，稍后重试")
    else:
        print(f"fork 已存在（id={fork['id']}）")

    # 分支：从上游默认分支拉一个
    branch = f"packages/yumees-screenmate-{args.version}"
    upstream_ref = request("GET", f"{API}/repos/{UPSTREAM}/git/ref/heads/{base}", token)
    sha = upstream_ref["object"]["sha"]
    existing = request("GET", f"{API}/repos/{FORK_OWNER}/winget-pkgs/git/ref/heads/{branch}", token, allow_404=True)
    if existing.get("ref"):
        print(f"分支已存在，复用：{branch}")
    else:
        request("POST", f"{API}/repos/{FORK_OWNER}/winget-pkgs/git/refs", token,
                data=json.dumps({"ref": f"refs/heads/{branch}", "sha": sha}).encode(),
                headers={"Content-Type": "application/json"})
        print(f"分支已创建：{branch}")

    if args.dry_run:
        return

    # 写文件（contents API，base64）
    for name in files:
        path = f"manifests/y/Yumees/ScreenMate/{args.version}/{name}"
        content = open(f"{manifest_dir}/{name}", "rb").read()
        # 上游要求文件以 LF 结尾、无 BOM
        content = content.replace(b"\r\n", b"\n")
        payload = {
            "message": f"Add Yumees.ScreenMate {args.version}",
            "content": base64.b64encode(content).decode(),
            "branch": branch,
        }
        cur = request("GET", f"{API}/repos/{FORK_OWNER}/winget-pkgs/contents/{path}?ref={branch}", token, allow_404=True)
        if cur.get("sha"):
            payload["sha"] = cur["sha"]
            payload["message"] = f"Update Yumees.ScreenMate {args.version}"
        request("PUT", f"{API}/repos/{FORK_OWNER}/winget-pkgs/contents/{path}", token,
                data=json.dumps(payload).encode(),
                headers={"Content-Type": "application/json"})
        print(f"  written {path}")

    # 建 PR
    pr_body = (
        f"New package: Yumees.ScreenMate ({args.version})\n\n"
        f"ScreenMate {args.version} —— Windows 托盘小工具：外接屏时接管（光标锁在主屏、"
        f"副屏显示插件面板/壁纸/被托管的应用窗口），支持插件、场景、定时与应用内检查更新。\n\n"
        f"- Release: https://github.com/{FORK_OWNER}/ScreenMate/releases/tag/v{args.version}\n"
        f"- 安装包 sha256 已填在 installer manifest 里（CI 会校验）\n"
    )
    pr = request("POST", f"{API}/repos/{UPSTREAM}/pulls", token,
                 data=json.dumps({
                     "title": f"New package: Yumees.ScreenMate ({args.version})",
                     "head": f"{FORK_OWNER}:{branch}",
                     "base": base,
                     "body": pr_body,
                 }).encode(),
                 headers={"Content-Type": "application/json"})
    print(f"\nPR 已创建：{pr['html_url']}")


if __name__ == "__main__":
    main()
