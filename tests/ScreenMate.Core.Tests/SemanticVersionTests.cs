using ScreenMate.Core.Update;

namespace ScreenMate.Core.Tests;

public class SemanticVersionTests
{
    [Theory]
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData("v1.2.3", 1, 2, 3)]
    [InlineData("0.1.0", 0, 1, 0)]
    [InlineData("2", 2, 0, 0)]
    [InlineData("2.5", 2, 5, 0)]
    public void TryParse_解析数字段(string text, int major, int minor, int patch)
    {
        Assert.True(SemanticVersion.TryParse(text, out var version));
        Assert.Equal(major, version.Major);
        Assert.Equal(minor, version.Minor);
        Assert.Equal(patch, version.Patch);
    }

    [Theory]
    [InlineData("1.2.3-beta.1")]
    [InlineData("1.2.3+build.7")]
    [InlineData("1.2.3-rc.1+build.7")]
    public void TryParse_解析预发布与构建段(string text)
    {
        Assert.True(SemanticVersion.TryParse(text, out var version));
        Assert.Equal("1.2.3", $"{version.Major}.{version.Minor}.{version.Patch}");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("1.2.3.4")]
    [InlineData("abc")]
    [InlineData("1.x.3")]
    [InlineData("1.2.3-")]
    public void TryParse_非法输入返回False(string? text)
    {
        Assert.False(SemanticVersion.TryParse(text, out _));
    }

    [Fact]
    public void Parse_非法输入抛异常()
    {
        Assert.Throws<FormatException>(() => SemanticVersion.Parse("1.2.3.4"));
    }

    [Fact]
    public void 比较_主次修订号按数值()
    {
        Assert.True(SemanticVersion.Parse("1.2.3") < SemanticVersion.Parse("1.2.4"));
        Assert.True(SemanticVersion.Parse("1.9.0") < SemanticVersion.Parse("1.10.0"));
        Assert.True(SemanticVersion.Parse("2.0.0") > SemanticVersion.Parse("1.99.99"));
        Assert.True(SemanticVersion.Parse("1.2.3") <= SemanticVersion.Parse("1.2.3"));
        Assert.True(SemanticVersion.Parse("1.2.3") >= SemanticVersion.Parse("1.2.3"));
    }

    [Fact]
    public void 比较_正式版高于预发布版()
    {
        Assert.True(SemanticVersion.Parse("1.0.0") > SemanticVersion.Parse("1.0.0-beta"));
        Assert.True(SemanticVersion.Parse("1.0.0-beta") < SemanticVersion.Parse("1.0.0"));
    }

    [Fact]
    public void 比较_预发布标识按规则排序()
    {
        Assert.True(SemanticVersion.Parse("1.0.0-alpha") < SemanticVersion.Parse("1.0.0-alpha.1"));
        Assert.True(SemanticVersion.Parse("1.0.0-alpha.1") < SemanticVersion.Parse("1.0.0-alpha.2"));
        Assert.True(SemanticVersion.Parse("1.0.0-alpha.9") < SemanticVersion.Parse("1.0.0-alpha.10"));
        Assert.True(SemanticVersion.Parse("1.0.0-alpha") < SemanticVersion.Parse("1.0.0-beta"));
        Assert.True(SemanticVersion.Parse("1.0.0-beta.2") < SemanticVersion.Parse("1.0.0-beta.11"));
        Assert.True(SemanticVersion.Parse("1.0.0-rc.1") < SemanticVersion.Parse("1.0.0"));
    }

    [Fact]
    public void 比较_构建元数据不参与比较()
    {
        Assert.Equal(SemanticVersion.Parse("1.0.0+a"), SemanticVersion.Parse("1.0.0+b"));
        Assert.Equal(0, SemanticVersion.Parse("1.0.0+a").CompareTo(SemanticVersion.Parse("1.0.0+b")));
    }

    [Theory]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("1.2.3-beta.1", "1.2.3-beta.1")]
    [InlineData("1.2.3+build", "1.2.3+build")]
    public void ToString_规范化往返(string input, string expected)
    {
        Assert.Equal(expected, SemanticVersion.Parse(input).ToString());
    }
}
