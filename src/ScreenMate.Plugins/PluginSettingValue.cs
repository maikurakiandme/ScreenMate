using System.Globalization;
using System.Text.Json;

namespace ScreenMate.Plugins;

/// <summary>
/// 插件设置项的值 ↔ JSON 的纯转换（设置窗口与插件之间只认 JSON）。
///
/// <para>下沉到这里的理由：这段逻辑原先写在 WPF 页面里，改坏了没法单测
/// （App 层没有自动化测试，见 docs/design/15 §4 与 AGENTS.md「App 层不写可测逻辑」）。</para>
/// </summary>
public static class PluginSettingValue
{
    /// <summary>
    /// 控件当前值 → JSON（点「保存」时写进插件设置存储）。
    /// </summary>
    /// <param name="setting">manifest 里的字段声明（决定按 bool / select / number / text 哪种存）。</param>
    /// <param name="booleanValue">布尔控件的值（非布尔字段传 null）。</param>
    /// <param name="textValue">文本 / 下拉控件的值（布尔字段传 null）。</param>
    public static JsonElement ToJson(PluginSetting setting, bool? booleanValue, string? textValue)
    {
        if (setting.IsBoolean)
        {
            return JsonSerializer.SerializeToElement(booleanValue == true);
        }

        var text = (textValue ?? string.Empty).Trim();

        if (setting.IsNumber && double.TryParse(text, out var number))
        {
            return JsonSerializer.SerializeToElement(number);
        }

        return JsonSerializer.SerializeToElement(text);
    }

    /// <summary>
    /// select 的存储值 → 选项下标（找不到 / 空值回退第 0 项，与宿主归一化默认值一致）。
    /// </summary>
    public static int OptionIndex(PluginSetting setting, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return 0;
        }

        for (var i = 0; i < setting.Options.Count; i++)
        {
            if (string.Equals(setting.Options[i], value, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>选项下标 → 存储值（越界返回空串，避免把界面索引写进设置）。</summary>
    public static string OptionValueAt(PluginSetting setting, int index)
        => index >= 0 && index < setting.Options.Count ? setting.Options[index] : string.Empty;

    /// <summary>
    /// JSON → 显示文本（加载页面时回填文本框 / 下拉框）。
    /// 数字用「0.##」格式化（整数不带小数点，最多两位小数）；非字符串一律当空串。
    /// </summary>
    public static string ToDisplayText(PluginSetting setting, JsonElement value)
    {
        if (setting.IsBoolean)
        {
            return value.ValueKind == JsonValueKind.True ? "true" : "false";
        }

        if (setting.IsNumber)
        {
            return value.ValueKind == JsonValueKind.Number
                ? value.GetDouble().ToString("0.##", CultureInfo.CurrentCulture)
                : string.Empty;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
    }

    /// <summary>
    /// JSON → 布尔值（勾选框回填）。
    /// </summary>
    public static bool ToBoolean(JsonElement value) => value.ValueKind == JsonValueKind.True;
}
