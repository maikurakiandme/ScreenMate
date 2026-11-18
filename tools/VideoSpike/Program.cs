using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace VideoSpike;

/// <summary>命令行参数。</summary>
internal sealed record SpikeOptions(string Mode, string ClipPath, int Seconds, bool Unfocused)
{
    public static SpikeOptions? Parse(string[] args)
    {
        string? mode = null;
        string? file = null;
        var seconds = 30;
        var unfocused = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--mode" when i + 1 < args.Length:
                    mode = args[++i].ToLowerInvariant();
                    break;
                case "--file" when i + 1 < args.Length:
                    file = args[++i];
                    break;
                case "--seconds" when i + 1 < args.Length:
                    seconds = int.Parse(args[++i]);
                    break;
                case "--unfocused":
                    unfocused = true;
                    break;
            }
        }

        if (mode is not ("webview" or "decoder") || file is null || !File.Exists(file))
        {
            return null;
        }

        return new SpikeOptions(mode, Path.GetFullPath(file), seconds, unfocused);
    }
}

/// <summary>采样结果累加器。</summary>
internal sealed class SpikeMetrics
{
    /// <summary>整机 CPU 占用（所有进程合计，百分比）。</summary>
    public List<double> MachineCpuSamples { get; } = new();

    /// <summary>本管线相关进程的 CPU 占用（百分比）。</summary>
    public List<double> PipelineCpuSamples { get; } = new();

    public List<long> PrivateBytes { get; } = new();

    /// <summary>管线相关进程的私有内存合计（含 WebView2 子进程）。</summary>
    public List<long> PipelineBytes { get; } = new();

    public int DroppedFrames { get; set; }

    public int TotalFrames { get; set; }

    /// <summary>实际呈现到屏幕的帧数（requestVideoFrameCallback 计数）。</summary>
    public int PresentedFrames { get; set; }

    public int Stalls { get; set; }

    public double? DecoderFps { get; set; }

    public string Summary() => JsonSerializer.Serialize(new
    {
        avgMachineCpuPercent = MachineCpuSamples.Count == 0 ? 0 : Math.Round(MachineCpuSamples.Average(), 1),
        peakMachineCpuPercent = MachineCpuSamples.Count == 0 ? 0 : Math.Round(MachineCpuSamples.Max(), 1),
        avgPipelineCpuPercent = PipelineCpuSamples.Count == 0 ? 0 : Math.Round(PipelineCpuSamples.Average(), 1),
        avgPrivateMb = PrivateBytes.Count == 0 ? 0 : Math.Round(PrivateBytes.Average() / 1024.0 / 1024.0, 1),
        avgPipelineMemoryMb = PipelineBytes.Count == 0 ? 0 : Math.Round(PipelineBytes.Average() / 1024.0 / 1024.0, 1),
        totalFrames = TotalFrames,
        droppedFrames = DroppedFrames,
        presentedFrames = PresentedFrames,
        presentedFps = PresentedFrames / 20.0,
        stalls = Stalls,
        decoderFps = DecoderFps,
    });
}

/// <summary>CPU 采样器：整机（所有进程）与指定管线进程（含本进程的后代进程）。</summary>
internal sealed class CpuSampler
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_BASIC_INFORMATION
    {
        public IntPtr ExitStatus;
        public IntPtr PebBaseAddress;
        public IntPtr AffinityMask;
        public IntPtr BasePriority;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr handle,
        int infoClass,
        ref PROCESS_BASIC_INFORMATION info,
        int size,
        out int returnLength);

    private Dictionary<int, TimeSpan> _lastCpu = new();
    private readonly HashSet<string> _pipelineNames;
    private readonly int _rootPid = Environment.ProcessId;
    private DateTime _lastStamp = DateTime.UtcNow;

    public CpuSampler(params string[] pipelineProcessNames)
        => _pipelineNames = new HashSet<string>(pipelineProcessNames, StringComparer.OrdinalIgnoreCase);

    /// <summary>取进程父 PID（无依赖的 NtQueryInformationProcess 方案）。</summary>
    private static int? ParentOf(Process process)
    {
        try
        {
            var info = new PROCESS_BASIC_INFORMATION();
            var status = NtQueryInformationProcess(process.Handle, 0, ref info, Marshal.SizeOf<PROCESS_BASIC_INFORMATION>(), out _);
            return status == 0 ? info.InheritedFromUniqueProcessId.ToInt32() : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>采样一次：返回（整机 CPU%，管线 CPU%，管线内存字节）。</summary>
    public (double Machine, double Pipeline, long PipelineBytes) Sample()
    {
        var now = DateTime.UtcNow;
        var elapsed = (now - _lastStamp).TotalMilliseconds;
        if (elapsed <= 0)
        {
            return (0, 0, 0);
        }

        var current = new Dictionary<int, TimeSpan>();
        var pipelineDelta = 0d;
        var pipelineBytes = 0L;
        var parents = new Dictionary<int, int>();
        var all = Process.GetProcesses();

        foreach (var process in all)
        {
            try
            {
                var cpu = process.TotalProcessorTime;
                current[process.Id] = cpu;

                var parent = ParentOf(process);
                if (parent is not null)
                {
                    parents[process.Id] = parent.Value;
                }
            }
            catch (Exception)
            {
                // 进程可能已退出或无权限。
            }
        }

        var descendants = Descendants(parents);

        foreach (var process in all)
        {
            try
            {
                if (!_pipelineNames.Contains(process.ProcessName))
                {
                    continue;
                }

                // 只统计本进程及其后代，避免把机器上其它 WebView2 实例算进来。
                if (process.Id != _rootPid && !descendants.Contains(process.Id))
                {
                    continue;
                }

                if (_lastCpu.TryGetValue(process.Id, out var previous))
                {
                    pipelineDelta += (process.TotalProcessorTime - previous).TotalMilliseconds;
                }

                pipelineBytes += process.PrivateMemorySize64;
            }
            catch (Exception)
            {
                // 进程可能已退出。
            }
        }

        var machineDelta = 0d;
        foreach (var (pid, cpu) in current)
        {
            if (_lastCpu.TryGetValue(pid, out var previous))
            {
                machineDelta += (cpu - previous).TotalMilliseconds;
            }
        }

        _lastCpu = current;
        _lastStamp = now;

        var cores = Environment.ProcessorCount;
        return (machineDelta / elapsed / cores * 100, pipelineDelta / elapsed / cores * 100, pipelineBytes);
    }

    /// <summary>本进程的所有后代 PID（含直接子进程与更深的层级）。</summary>
    private HashSet<int> Descendants(Dictionary<int, int> parents)
    {
        var result = new HashSet<int>();
        var frontier = new List<int> { _rootPid };

        while (frontier.Count > 0)
        {
            var next = new List<int>();
            foreach (var (pid, parent) in parents)
            {
                if (frontier.Contains(parent) && result.Add(pid))
                {
                    next.Add(pid);
                }
            }

            frontier = next;
        }

        return result;
    }
}

internal static class Program
{
    private static readonly SpikeMetrics Metrics = new();

    [STAThread]
    private static int Main(string[] args)
    {
        var options = SpikeOptions.Parse(args);
        if (options is null)
        {
            Console.WriteLine("用法：VideoSpike --mode webview|decoder --file <path> [--seconds 30]");
            return 1;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        var window = new Window
        {
            Title = $"VideoSpike {options.Mode}",
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = true,
            Background = Brushes.Black,
            ShowActivated = !options.Unfocused,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 0,
            Top = 0,
            Width = SystemParameters.PrimaryScreenWidth,
            Height = SystemParameters.PrimaryScreenHeight,
        };

        if (options.Mode == "webview")
        {
            var web = new WebView2();
            window.Content = web;
            window.Loaded += async (_, _) => await RunWebViewAsync(web, options);
        }
        else
        {
            window.Loaded += (_, _) => RunDecoderAsync(options);
        }

        app.Run(window);
        Console.WriteLine(Metrics.Summary());
        return 0;
    }

    /// <summary>A 路线：WebView2 内 &lt;video&gt;（Chromium 硬解，零新依赖）。</summary>
    private static async Task RunWebViewAsync(WebView2 web, SpikeOptions options)
    {
        await web.EnsureCoreWebView2Async();
        var core = web.CoreWebView2;

        var mediaDir = Path.GetDirectoryName(options.ClipPath)!;
        core.SetVirtualHostNameToFolderMapping(
            "spike.local",
            mediaDir,
            CoreWebView2HostResourceAccessKind.Allow);

        core.WebMessageReceived += (_, e) =>
        {
            try
            {
                using var doc = JsonDocument.Parse(e.TryGetWebMessageAsString());
                var root = doc.RootElement;
                Metrics.TotalFrames = root.GetProperty("frames").GetInt32();
                Metrics.DroppedFrames = root.GetProperty("dropped").GetInt32();
                Metrics.PresentedFrames = root.GetProperty("presented").GetInt32();
            }
            catch (Exception)
            {
                // 忽略非 JSON 消息。
            }
        };

        var fileName = Path.GetFileName(options.ClipPath);
        core.NavigateToString($$"""
            <html>
            <body style="margin:0;background:#000;overflow:hidden">
            <video id="v" src="https://spike.local/{{fileName}}" autoplay muted loop playsinline
                   style="width:100vw;height:100vh;object-fit:fill"></video>
            <script>
              const v = document.getElementById('v');
              let presented = 0;
              const onFrame = () => { presented++; v.requestVideoFrameCallback(onFrame); };
              v.requestVideoFrameCallback(onFrame);
              setInterval(() => {
                const q = v.getVideoPlaybackQuality ? v.getVideoPlaybackQuality() : { totalVideoFrames: 0, droppedVideoFrames: 0 };
                chrome.webview.postMessage(JSON.stringify({ frames: q.totalVideoFrames, dropped: q.droppedVideoFrames, presented: presented }));
              }, 1000);
            </script>
            </body></html>
            """);

        StartSampling(options, new CpuSampler("VideoSpike", "msedgewebview2"));
    }

    /// <summary>
    /// B 路线代理：独立进程 + GPU 硬解（ffmpeg -hwaccel cuda），代表 MF / libmpv 这类
    /// 「独立子进程 + 硬解」管线。注意：只解码不渲染到屏幕（null 输出），
    /// 因此代表解码侧成本，不含合成/呈现成本。
    /// </summary>
    private static void RunDecoderAsync(SpikeOptions options)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "ffmpeg",
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("-hide_banner");
        startInfo.ArgumentList.Add("-loglevel");
        startInfo.ArgumentList.Add("info");
        startInfo.ArgumentList.Add("-re");
        startInfo.ArgumentList.Add("-hwaccel");
        startInfo.ArgumentList.Add("cuda");
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add(options.ClipPath);
        startInfo.ArgumentList.Add("-an");
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add("null");
        startInfo.ArgumentList.Add("-");

        Process? ffmpeg = null;
        try
        {
            ffmpeg = Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"无法启动 ffmpeg：{ex.Message}");
        }

        if (ffmpeg is not null)
        {
            ffmpeg.ErrorDataReceived += (_, e) =>
            {
                var line = e.Data;
                if (string.IsNullOrEmpty(line) || !line.Contains("fps=", StringComparison.Ordinal))
                {
                    return;
                }

                var index = line.LastIndexOf("fps=", StringComparison.Ordinal);
                var tail = line[(index + 4)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (tail.Length > 0 && double.TryParse(tail[0], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var fps))
                {
                    Metrics.DecoderFps = Math.Round(fps, 1);
                }
            };
            ffmpeg.BeginErrorReadLine();
        }

        StartSampling(options, new CpuSampler("ffmpeg"));

        var killer = new DispatcherTimer { Interval = options.Seconds * TimeSpan.FromSeconds(1) };
        killer.Tick += (_, _) =>
        {
            killer.Stop();
            try
            {
                ffmpeg?.Kill(true);
            }
            catch (Exception)
            {
                // 忽略。
            }
        };
        killer.Start();
    }

    private static void StartSampling(SpikeOptions options, CpuSampler sampler)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            var (machine, pipeline, pipelineBytes) = sampler.Sample();
            Metrics.MachineCpuSamples.Add(machine);
            Metrics.PipelineCpuSamples.Add(pipeline);
            Metrics.PipelineBytes.Add(pipelineBytes);

            var privateMb = Process.GetCurrentProcess().PrivateMemorySize64 / 1024 / 1024;
            Metrics.PrivateBytes.Add((long)(privateMb * 1024 * 1024));

            Console.WriteLine(
                $"t={DateTime.Now:HH:mm:ss} machine={machine,6:F1}% pipeline={pipeline,6:F1}% private={privateMb,5:F0}MB " +
                $"pipelineMem={pipelineBytes / 1024 / 1024,5:F0}MB " +
                $"frames={Metrics.TotalFrames} dropped={Metrics.DroppedFrames} presented={Metrics.PresentedFrames} stalls={Metrics.Stalls} " +
                $"decoderFps={Metrics.DecoderFps?.ToString() ?? "-"}");
        };
        timer.Start();

        var closer = new DispatcherTimer { Interval = options.Seconds * TimeSpan.FromSeconds(1) };
        closer.Tick += (_, _) =>
        {
            closer.Stop();
            timer.Stop();
            Application.Current.Shutdown();
        };
        closer.Start();
    }
}
