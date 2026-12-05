using System.Runtime.InteropServices;

namespace ScreenMate.App.Interop;

/// <summary>一条性能计数器读数（实例名 + 值 + 状态码）。</summary>
/// <param name="InstanceName">实例名（GPU Engine / GPU Adapter Memory 的实例名带 LUID）。</param>
/// <param name="Value">数值（状态码非 0 时为 NaN，表示这轮没采到）。</param>
/// <param name="Status">PDH 状态码（0 = 正常）。</param>
internal readonly record struct PdhCounterValue(string InstanceName, double Value, uint Status);

/// <summary>
/// PDH 性能计数器读取（纯 P/Invoke，不引依赖）。
///
/// <para>用途：
/// <list type="bullet">
/// <item><c>\GPU Engine(*)\Utilization Percentage</c> → 每块 GPU 的占用率（含实例名里的 LUID）；</item>
/// <item><c>\GPU Adapter Memory(*)\Dedicated Usage</c> / <c>Shared Usage</c> → 每块 GPU 的显存占用；</item>
/// <item><c>\Thermal Zone Information(*)\Temperature</c> → ACPI 热区温度。</item>
/// </list></para>
///
/// <para>用 <c>PdhAddEnglishCounter</c> 而不是 <c>PdhAddCounter</c>：中文系统上计数器名字是本地化的
/// （「GPU 引擎」），英文名接口在所有语言下都一致。</para>
///
/// <para>性能：一次 <c>PdhCollectQueryData</c> + 一次数组读取就能拿到全部实例，
/// 比 WMI 查 <c>Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine</c> 快一个量级
/// （本机实测：PDH 约几毫秒，WMI 约 500ms）。</para>
/// </summary>
internal sealed class PdhCounterSet : IDisposable
{
    /// <summary>PDH_FMT_DOUBLE。</summary>
    private const uint PdhFmtDouble = 0x00000200;

    /// <summary>PDH_FMT_NOCAP100：百分比不要被钳到 100（多核 CPU 会超过 100）。</summary>
    private const uint PdhFmtNoCap100 = 0x00008000;

    /// <summary>PDH_MORE_DATA：缓冲区不够，让调用方按返回的大小重新分配。</summary>
    private const uint PdhMoreData = 0x800007D2;

    private readonly IntPtr _query;
    private readonly Dictionary<string, IntPtr> _counters = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    private PdhCounterSet(IntPtr query)
    {
        _query = query;
    }

    /// <summary>打开查询并注册计数器；一个都注册不上就返回 null（该计数器集不存在）。</summary>
    public static PdhCounterSet? TryOpen(params string[] counterPaths)
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out var query) != 0)
        {
            return null;
        }

        var set = new PdhCounterSet(query);
        foreach (var path in counterPaths)
        {
            if (PdhAddEnglishCounter(query, path, IntPtr.Zero, out var counter) == 0)
            {
                set._counters[path] = counter;
            }
        }

        if (set._counters.Count == 0)
        {
            set.Dispose();
            return null;
        }

        return set;
    }

    /// <summary>该计数器是否注册成功。</summary>
    public bool Has(string path) => _counters.ContainsKey(path);

    /// <summary>采集一轮数据（下一轮读取前必须先调用）。</summary>
    public void Collect()
    {
        if (_disposed)
        {
            return;
        }

        PdhCollectQueryData(_query);
    }

    /// <summary>读取某个计数器的全部实例（实例名 + 值）。</summary>
    public IReadOnlyList<PdhCounterValue> Read(string path)
    {
        if (_disposed || !_counters.TryGetValue(path, out var counter))
        {
            return Array.Empty<PdhCounterValue>();
        }

        var format = PdhFmtDouble | PdhFmtNoCap100;
        uint bufferSize = 0;
        uint itemCount = 0;

        var status = PdhGetFormattedCounterArray(counter, format, ref bufferSize, out itemCount, IntPtr.Zero);
        if (status != PdhMoreData && status != 0)
        {
            return Array.Empty<PdhCounterValue>();
        }

        if (bufferSize == 0)
        {
            return Array.Empty<PdhCounterValue>();
        }

        var buffer = Marshal.AllocHGlobal((int)bufferSize);
        try
        {
            status = PdhGetFormattedCounterArray(counter, format, ref bufferSize, out itemCount, buffer);
            if (status != 0)
            {
                return Array.Empty<PdhCounterValue>();
            }

            var stride = Marshal.SizeOf<PdhFmtCounterValueItem>();
            var values = new List<PdhCounterValue>((int)itemCount);
            for (var i = 0; i < itemCount; i++)
            {
                var item = Marshal.PtrToStructure<PdhFmtCounterValueItem>(IntPtr.Add(buffer, (int)(i * stride)));
                var name = Marshal.PtrToStringUni(item.Name) ?? string.Empty;
                var value = item.Value.Status == 0 ? item.Value.DoubleValue : double.NaN;
                values.Add(new PdhCounterValue(name, value, item.Value.Status));
            }

            return values;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_query != IntPtr.Zero)
        {
            PdhCloseQuery(_query);
        }
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string fullCounterPath, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArray(
        IntPtr counter,
        uint format,
        ref uint bufferSize,
        out uint itemCount,
        IntPtr itemBuffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);

    /// <summary>PDH_FMT_COUNTERVALUE_ITEM_W：实例名指针 + 数值。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFmtCounterValueItem
    {
        public IntPtr Name;

        public PdhFmtCounterValue Value;
    }

    /// <summary>PDH_FMT_COUNTERVALUE：状态码 + 数值联合体（double 在偏移 8）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFmtCounterValue
    {
        public uint Status;

        public uint Reserved;

        public double DoubleValue;
    }
}
