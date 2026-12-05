using System.Management;
using ScreenMate.Core.Monitoring;

namespace ScreenMate.App.Interop;

/// <summary>
/// WMI 传感器读取（系统风扇转速、主板/ACPI 温度）。
///
/// <para>只有 WMI 能拿到「风扇转速（RPM）」：Windows 没有 PDH 风扇计数器，
/// <c>Win32_Fan</c> 是唯一的系统接口。<b>笔记本通常不暴露</b>（本机实测为空），
/// 这时 UI 显示「—」。</para>
///
/// <para>温度分两个来源，必须分开标：
/// <list type="bullet">
/// <item><c>MSFT_MotherboardTemperature</c>（root/wmi）→ <b>真 CPU 温度</b>，只有桌面主板有；</item>
/// <item><c>MSAcpi_ThermalZoneTemperature</c>（root/wmi）→ ACPI 热区，笔记本上是<b>机身温度</b>。</item>
/// </list></para>
///
/// <para>WMI 单次查询约 20~100ms → 调用方按 5 秒节流，不要每个采样周期都查。</para>
/// </summary>
internal static class WmiSensors
{
    private const string DefaultScope = @"\\.\root\cimv2";
    private const string HardwareScope = @"\\.\root\wmi";

    /// <summary>读系统风扇（机箱风扇）。没有暴露时返回空列表。</summary>
    public static IReadOnlyList<FanReading> ReadFans()
    {
        var fans = new List<FanReading>();

        foreach (var obj in Query(DefaultScope, "SELECT Name, ActualSpeed, DesiredSpeed FROM Win32_Fan"))
        {
            using (obj)
            {
                var name = ReadString(obj, "Name");
                var actual = ReadNumber(obj, "ActualSpeed");
                var desired = ReadNumber(obj, "DesiredSpeed");

                // 多数机器 ActualSpeed 恒为 0（驱动不实现），退到 DesiredSpeed。
                var rpm = actual > 0 ? actual : desired;
                if (rpm <= 0)
                {
                    continue;
                }

                fans.Add(new FanReading(
                    string.IsNullOrWhiteSpace(name) ? "机箱风扇" : name,
                    rpm,
                    "WMI"));
            }
        }

        return fans;
    }

    /// <summary>读温度：优先主板传感器（真 CPU 温度），其次 ACPI 热区（机身温度）。</summary>
    public static IReadOnlyList<TemperatureReading> ReadTemperatures()
    {
        var readings = new List<TemperatureReading>();

        foreach (var obj in Query(HardwareScope, "SELECT InstanceName, CurrentTemperature FROM MSFT_MotherboardTemperature"))
        {
            using (obj)
            {
                var celsius = ReadTemperature(obj, "CurrentTemperature");
                if (celsius is null)
                {
                    continue;
                }

                readings.Add(new TemperatureReading("CPU", celsius.Value, "CPU"));
            }
        }

        if (readings.Count == 0)
        {
            foreach (var obj in Query(HardwareScope, "SELECT InstanceName, CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"))
            {
                using (obj)
                {
                    var celsius = ReadTemperature(obj, "CurrentTemperature");
                    if (celsius is null)
                    {
                        continue;
                    }

                    readings.Add(new TemperatureReading("ACPI", celsius.Value, "ACPI"));
                }
            }
        }

        return readings;
    }

    private static double? ReadTemperature(ManagementObject obj, string property)
    {
        var value = ReadNumber(obj, property);
        if (value <= 0)
        {
            return null;
        }

        // WMI 的 CurrentTemperature 单位是 0.1 开尔文。
        return ThermalMath.TenthsOfKelvinToCelsius(value);
    }

    private static double ReadNumber(ManagementObject obj, string property)
    {
        try
        {
            var value = obj[property];
            return value is null ? 0 : Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static string ReadString(ManagementObject obj, string property)
    {
        try
        {
            return obj[property]?.ToString() ?? string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static List<ManagementObject> Query(string scope, string wql)
    {
        var objects = new List<ManagementObject>();
        try
        {
            using var searcher = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(wql));
            using var results = searcher.Get();
            foreach (ManagementObject obj in results)
            {
                objects.Add(obj);
            }
        }
        catch (Exception)
        {
            // WMI 不可用 / 类不存在 / 权限不足 → 没有这类数据。
            return objects;
        }

        return objects;
    }
}
