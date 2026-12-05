using System.Text.Json;
using ScreenMate.App.Monitoring;

namespace ScreenMate.App.Diagnostics;

/// <summary>
/// 系统状态探针（诊断工具）：<c>ScreenMate.App.exe --sys-stats-probe</c>。
///
/// <para>在单实例互斥体之前分流，不影响正在运行的实例。用途：
/// 「这台机器上能拿到哪些传感器数据」——显卡列表、LUID、占用率、温度来源、风扇。</para>
///
/// <para>采两轮：PDH 的 GPU 引擎计数器要两次 <c>PdhCollectQueryData</c> 才有值
/// （第一轮是无效数据）。</para>
/// </summary>
internal static class SysStatsProbe
{
    public static void Run(Action<string> log)
    {
        var options = new JsonSerializerOptions { WriteIndented = true };

        using var sampler = new SystemStatsSampler();
        for (var round = 1; round <= 2; round++)
        {
            var snapshot = sampler.Sample();
            log($"[sys-stats-probe] 第 {round} 轮：{JsonSerializer.Serialize(snapshot, options)}");

            if (round == 1)
            {
                Thread.Sleep(1500);
            }
        }
    }
}
