# VideoSpike — 视频壁纸解码管线选型 spike（已归档）

> 📦 **已归档**（2026-12-03，从 `tools/` 移入 `tools/archive/`）：选型已定且已实现，
> 这个 spike 不再是活跃工具。**保留**是为了将来要验证「独立解码进程」这条备选路线时能直接复用。
> 结论：**v1 用 WebView2 内的 `<video>` 背景层**（系统硬解），不引入独立解码进程。
> 结论与实测数据见 `docs/research/04-video-decode-pipeline.md`。
> 日常验证入口见 `tools/check.ps1`；本工具**不在** `ScreenMate.slnx` 里，不随包分发。

## 模式

| `--mode` | 含义 |
|---|---|
| `webview` | A 路线：全屏 WebView2 窗口里用 `<video>` 播（对应产品实现） |
| `decoder` | B 路线代理：`ffmpeg -hwaccel cuda -re` 独立进程硬解，输出到 null（代表「独立子进程 + 硬解」的成本，不含渲染） |

其它开关：`--seconds N`（采样时长，默认 30）、`--unfocused`（窗口不激活，模拟「壁纸在副屏未聚焦」）。

## 运行

```bash
# 生成测试素材（需要 ffmpeg，本机已装 winget 版 Gyan.FFmpeg）
ffmpeg -hide_banner -loglevel error -f lavfi -i testsrc2=size=1920x1080:rate=30 -t 60 -c:v libx264 -preset veryfast -pix_fmt yuv420p media/clip-1080p.mp4
ffmpeg -hide_banner -loglevel error -f lavfi -i testsrc2=size=3840x2160:rate=30 -t 30 -c:v libx264 -preset veryfast -pix_fmt yuv420p media/clip-4k.mp4

dotnet build -c Release

# CPU / 内存 / 呈现帧率
./bin/Release/net10.0-windows/VideoSpike.exe --mode webview --file media/clip-1080p.mp4 --seconds 20

# GPU 引擎采样（另开一个窗口）
powershell -ExecutionPolicy Bypass -File sample-gpu.ps1 -Seconds 24 -Out gpu-1080p.csv
```

## 指标口径

- `pipeline`：本进程及其后代进程（WebView2 浏览器/GPU 子进程、ffmpeg）的 CPU 合计；
- `presented`：`requestVideoFrameCallback` 计数 —— 实际呈现到屏幕的帧数（比 Chromium 自报 dropped 更贴近肉眼观感）；
- `video codec`（GPU Engine 计数器）：Windows 上报的视频解码引擎占用，实测为 AMD VCN；
- `nvUtil/nvMemMB`：nvidia-smi 的 dGPU 利用率/显存（用于确认是否走了独显）。

## 辅助脚本

| 脚本 | 用途 |
|---|---|
| `sample-gpu.ps1` | GPU 引擎采样（Windows「GPU Engine」计数器 + nvidia-smi），输出 CSV |
| `dump-gpu-engines.ps1` | 打印当前各 GPU 引擎占用（快速排查硬解是否生效） |
| `focus-screenmate.ps1` | 把 ScreenMate 窗口置前并打印其矩形（便于截图核对） |

## 注意

- 本工具**不在** `ScreenMate.slnx` 里，不随包分发（符合 AGENTS.md「tools/ 不随包分发」）。
- `media/` 与 `*.csv` 是生成物，不进 git。
- **注意**：`.NET 10` 的 WPF 已移除 WMP 媒体栈（`MediaPlayerElement` / `System.Windows.Media.MediaPlayer` 不存在），所以「MF 路线」不能用 WPF 渲染，只能用独立进程代理。
