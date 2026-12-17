using System.Text.Json;
using ScreenMate.Core.Settings;

namespace ScreenMate.Core.Bridge;

/// <summary>
/// 桥参数读取的纯函数集合（页面是不可信输入源，这里必须自己兜底 → 可单测）。
///
/// <para>协议见 docs/design/02-plugin-api-v1.md；布局解析见 docs/design/13-cursor-boundary-and-layout.md。</para>
/// </summary>
public static class BridgeParameters
{
    /// <summary>读字符串参数（不存在或类型不符返回空串）。</summary>
    public static string ReadString(JsonElement parameters, string name)
    {
        if (parameters.ValueKind == JsonValueKind.Object
            && parameters.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String)
        {
            return value.GetString() ?? string.Empty;
        }

        return string.Empty;
    }

    /// <summary>读可选字符串参数（不存在返回 null，用于区分「没传」与「传了空串」）。</summary>
    public static string? ReadOptionalString(JsonElement parameters, string name)
    {
        if (parameters.ValueKind == JsonValueKind.Object
            && parameters.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String)
        {
            return value.GetString() ?? string.Empty;
        }

        return null;
    }

    /// <summary>读插件 id 参数。</summary>
    public static string? ReadPluginId(JsonElement parameters)
    {
        if (parameters.ValueKind == JsonValueKind.Object
            && parameters.TryGetProperty("pluginId", out var id)
            && id.ValueKind == JsonValueKind.String)
        {
            return id.GetString();
        }

        return null;
    }

    /// <summary>读布尔参数（不存在或类型不符返回默认值）。</summary>
    public static bool ReadBool(JsonElement parameters, string name, bool defaultValue = false)
    {
        if (parameters.ValueKind == JsonValueKind.Object
            && parameters.TryGetProperty(name, out var value))
        {
            if (value.ValueKind == JsonValueKind.True)
            {
                return true;
            }

            if (value.ValueKind == JsonValueKind.False)
            {
                return false;
            }
        }

        return defaultValue;
    }

    /// <summary>读日志消息参数。</summary>
    public static string ReadMessage(JsonElement parameters)
        => ReadString(parameters, "message");

    /// <summary>
    /// 解析页面回传的布局（比例 0..1）并夹到合法范围。
    /// 页面是不可信输入源（第三方插件与页面同源），这里必须自己兜底。
    /// </summary>
    public static List<LayoutItem> ParseLayoutItems(JsonElement parameters)
    {
        var result = new List<LayoutItem>();
        if (parameters.ValueKind != JsonValueKind.Object
            || !parameters.TryGetProperty("items", out var items)
            || items.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var element in items.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var id = element.TryGetProperty("id", out var idElement)
                && idElement.ValueKind == JsonValueKind.String
                    ? idElement.GetString()
                    : null;
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var width = Math.Clamp(ReadDouble(element, "w"), 0.02, 1);
            var height = Math.Clamp(ReadDouble(element, "h"), 0.02, 1);

            result.Add(new LayoutItem
            {
                PluginId = id!,
                X = Math.Clamp(ReadDouble(element, "x"), 0, 1 - width),
                Y = Math.Clamp(ReadDouble(element, "y"), 0, 1 - height),
                W = width,
                H = height,
            });
        }

        return result;
    }

    /// <summary>
    /// 解析布局编辑器偏好（layout.prefs）。页面是不可信输入源：布尔值要验类型，密度走白名单。
    /// </summary>
    public static LayoutEditorPrefs ParseLayoutEditorPrefs(JsonElement parameters)
    {
        var result = new LayoutEditorPrefs();
        if (parameters.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        if (parameters.TryGetProperty("gridVisible", out var gridVisible)
            && gridVisible.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            result.GridVisible = gridVisible.GetBoolean();
        }

        if (parameters.TryGetProperty("snapEnabled", out var snapEnabled)
            && snapEnabled.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            result.SnapEnabled = snapEnabled.GetBoolean();
        }

        if (parameters.TryGetProperty("density", out var density) && density.ValueKind == JsonValueKind.String)
        {
            result.Density = LayoutEditorPrefs.NormalizeDensity(density.GetString());
        }

        return result;
    }

    private static double ReadDouble(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number
                ? value.GetDouble()
                : 0;
    }
}
