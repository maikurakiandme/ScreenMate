using ScreenMate.Core.Themes;

namespace ScreenMate.Tests;

/// <summary>
/// 高对比度判读（纯逻辑部分）。
///
/// <para><b>回归</b>（2026-12-10 真机）：Windows 开启高对比度时 <c>Flags</c> 写的是 <b>127</b>（位掩码），
/// 旧实现只认 <c>== 1</c> → 真实高对比度下界面完全不跟随系统色。</para>
/// </summary>
public sealed class ThemeSystemProbeTests
{
    [Theory]
    [InlineData(1)]     // 只有 HCF_HIGHCONTRASTON
    [InlineData(127)]   // Windows 实际写的值（0x7F）
    [InlineData(3)]
    [InlineData(0x7FFFFFFF)]
    public void FlagsWithTheHighContrastBitMeanOn(int flags)
        => Assert.True(ThemeSystemProbe.IsHighContrastFlags(flags));

    [Theory]
    [InlineData(0)]
    [InlineData(2)]     // 其它 HCF_* 位，没有 HIGHCONTRASTON
    [InlineData(126)]
    public void FlagsWithoutTheHighContrastBitMeanOff(int flags)
        => Assert.False(ThemeSystemProbe.IsHighContrastFlags(flags));

    [Fact]
    public void MissingValueMeansOff()
        => Assert.False(ThemeSystemProbe.IsHighContrastFlags(null));

    [Theory]
    [InlineData(127, 127)]
    [InlineData("127", 127)]   // 真机：Flags 是字符串
    [InlineData(" 1 ", 1)]
    [InlineData(0, 0)]
    public void RegistryValuesConvertToInt(object value, int expected)
        => Assert.Equal(expected, ThemeSystemProbe.ToInt(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    public void NonNumericRegistryValuesBecomeNull(object? value)
        => Assert.Null(ThemeSystemProbe.ToInt(value));

    [Fact]
    public void StringFlagsAreAlsoJudgedByTheBit()
        => Assert.True(ThemeSystemProbe.IsHighContrastFlags(ThemeSystemProbe.ToInt("127")));
}
