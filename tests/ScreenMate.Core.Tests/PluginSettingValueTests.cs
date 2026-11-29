using System.Text.Json;
using ScreenMate.Plugins;

namespace ScreenMate.Core.Tests;

/// <summary>
/// 插件设置项的值 ↔ JSON 转换（从 WPF 页面下沉到 Plugins，纯逻辑）。
/// </summary>
public class PluginSettingValueTests
{
    private static PluginSetting Setting(string type, params string[] options)
        => new("key", type, "标签", default, options);

    [Fact]
    public void ToJson_布尔字段_存布尔()
    {
        var json = PluginSettingValue.ToJson(Setting("boolean"), true, null);

        Assert.Equal(JsonValueKind.True, json.ValueKind);
    }

    [Fact]
    public void ToJson_布尔字段未勾选_存false()
    {
        var json = PluginSettingValue.ToJson(Setting("boolean"), false, null);

        Assert.Equal(JsonValueKind.False, json.ValueKind);
    }

    [Fact]
    public void ToJson_文本字段_去掉首尾空白()
    {
        var json = PluginSettingValue.ToJson(Setting("string"), null, "  hello  ");

        Assert.Equal("hello", json.GetString());
    }

    [Fact]
    public void ToJson_数字字段_存数字()
    {
        var json = PluginSettingValue.ToJson(Setting("number"), null, "42");

        Assert.Equal(JsonValueKind.Number, json.ValueKind);
        Assert.Equal(42, json.GetDouble());
    }

    [Fact]
    public void ToJson_数字字段输入非法_回退存字符串()
    {
        // 不是合法数字就当文本存，不能把用户输入弄丢。
        var json = PluginSettingValue.ToJson(Setting("number"), null, "abc");

        Assert.Equal(JsonValueKind.String, json.ValueKind);
        Assert.Equal("abc", json.GetString());
    }

    [Fact]
    public void ToJson_下拉字段_存选中项()
    {
        var json = PluginSettingValue.ToJson(Setting("select", "cn", "intl"), null, "intl");

        Assert.Equal("intl", json.GetString());
    }

    [Fact]
    public void ToJson_下拉字段没选中_存空串()
    {
        var json = PluginSettingValue.ToJson(Setting("select", "cn", "intl"), null, string.Empty);

        Assert.Equal(string.Empty, json.GetString());
    }

    [Fact]
    public void ToDisplayText_数字_最多两位小数()
    {
        var value = JsonSerializer.SerializeToElement(12.345);

        Assert.Equal("12.35", PluginSettingValue.ToDisplayText(Setting("number"), value));
    }

    [Fact]
    public void ToDisplayText_数字为整数_不带小数点()
    {
        var value = JsonSerializer.SerializeToElement(7d);

        Assert.Equal("7", PluginSettingValue.ToDisplayText(Setting("number"), value));
    }

    [Fact]
    public void ToDisplayText_非数字JSON_返回空串()
    {
        var value = JsonSerializer.SerializeToElement("abc");

        Assert.Equal(string.Empty, PluginSettingValue.ToDisplayText(Setting("number"), value));
    }

    [Fact]
    public void ToDisplayText_字符串字段_原样返回()
    {
        var value = JsonSerializer.SerializeToElement("hello");

        Assert.Equal("hello", PluginSettingValue.ToDisplayText(Setting("string"), value));
    }

    [Theory]
    [InlineData(JsonValueKind.True, true)]
    [InlineData(JsonValueKind.False, false)]
    [InlineData(JsonValueKind.String, false)]
    [InlineData(JsonValueKind.Null, false)]
    public void ToBoolean_只认真布尔值(JsonValueKind kind, bool expected)
    {
        using var doc = JsonDocument.Parse(kind switch
        {
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.String => "\"true\"",
            _ => "null",
        });

        Assert.Equal(expected, PluginSettingValue.ToBoolean(doc.RootElement));
    }
}
