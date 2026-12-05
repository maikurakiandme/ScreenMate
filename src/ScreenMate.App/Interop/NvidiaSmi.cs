using System.Diagnostics;
using ScreenMate.Core.Monitoring;

namespace ScreenMate.App.Interop;

/// <summary>
/// 调用 <c>nvidia-smi</c> 读 NVIDIA 显卡的温度 / 风扇 / 功耗。
///
/// <para>为什么走外部工具而不是 WMI：NVIDIA 驱动没有公开 WMI 温度计数器，
/// <c>nvidia-smi</c> 是唯一免驱动的官方读数通道（驱动自带，路径在 System32）。</para>
///
/// <para>其它厂商（AMD / Intel）没有等价手段 → 那些字段在快照里是 null，
/// UI 显示「—」，不猜、不填 0。</para>
/// </summary>
internal static class NvidiaSmi
{
    private const string QueryArguments =
        "--query-gpu=name,temperature.gpu,utilization.gpu,fan.speed,memory.used,memory.total,power.draw " +
        "--format=csv,noheader,nounits";

    /// <summary>读一轮；nvidia-smi 不存在 / 超时 / 输出异常都返回空列表。</summary>
    public static IReadOnlyList<NvidiaGpuReading> Query()
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "nvidia-smi",
                Arguments = QueryArguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return Array.Empty<NvidiaGpuReading>();
            }

            // stdout / stderr 都异步读干：否则管道写满时 nvidia-smi 会卡住（死锁）。
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();

            // 先等进程退出（带超时）：ReadToEnd 会一直阻塞到 EOF，nvidia-smi 挂住时靠这个超时兼底。
            if (!process.WaitForExit(3000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception)
                {
                    // 杀不掉就算了，输出照样解析。
                }

                return Array.Empty<NvidiaGpuReading>();
            }

            _ = errorTask;
            return NvidiaSmiParser.Parse(outputTask.GetAwaiter().GetResult());
        }
        catch (Exception)
        {
            // 没有 NVIDIA 驱动 / nvidia-smi 不在 PATH → 没有 NVIDIA 数据。
            return Array.Empty<NvidiaGpuReading>();
        }
    }
}
