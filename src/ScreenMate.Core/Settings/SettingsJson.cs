using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenMate.Core.Settings;

/// <summary>
/// settings.json 的序列化设置（读写与深拷贝共用一份）。
///
/// 为什么单独抽出来：<see cref="SettingsStore" /> 负责落盘，<see cref="AppSettingsClone" />
/// 负责深拷贝 —— 两边必须用**同一套**序列化规则，否则拷贝出来的对象与磁盘上的形态不一致
/// （枚举写成数字 vs 字符串）。
/// </summary>
public static class SettingsJson
{
    /// <summary>共享的序列化选项。</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };
}
