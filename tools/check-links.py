"""Markdown 内部链接检查：断链 = 0 才算过。

用法：python tools/check-links.py
退出码：0 = 无断链；1 = 有断链（逐条打印 文件:行号 -> 目标）。

检查范围：仓库内所有 .md（跳过 .git / .pi / dist / bin / obj）。
链接形式：`[文字](目标.md)`、`[文字](相对/路径.md#锚点)`。
外链（http/https/mailto）不检查。
"""
import io
import os
import re
import sys

SKIP_DIRS = {'.git', '.pi', 'dist', 'bin', 'obj', 'node_modules'}
LINK_RE = re.compile(r'\]\(([^)#\s]+?)(?:#[^)]*)?\)')


def main() -> int:
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    bad = []
    for dirpath, dirs, files in os.walk(root):
        dirs[:] = [d for d in dirs if d not in SKIP_DIRS]
        for name in files:
            if not name.endswith('.md'):
                continue
            path = os.path.join(dirpath, name)
            text = io.open(path, encoding='utf-8').read()
            for m in LINK_RE.finditer(text):
                target = m.group(1)
                if target.startswith(('http://', 'https://', 'mailto:')):
                    continue
                candidate = os.path.normpath(os.path.join(dirpath, target))
                if not os.path.exists(candidate):
                    line = text[:m.start()].count('\n') + 1
                    rel = os.path.relpath(path, root)
                    bad.append(f'{rel}:{line}  -> {target}')

    for b in bad:
        print(b)
    print(f'--- 断链 {len(bad)} 条 ---')
    return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main())
