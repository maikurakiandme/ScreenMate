using ScreenMate.Core.Secrets;

namespace ScreenMate.Core.Tests;

/// <summary>
/// 密钥「测试连接」的结论翻译（docs/design/12 踩过的坑：HTTP 200 + 业务错误码 = 假 Key）。
/// </summary>
public class SecretProbeTests
{
    [Fact]
    public void ReadBusinessError_空响应体_返回null()
    {
        Assert.Null(SecretProbe.ReadBusinessError(null));
        Assert.Null(SecretProbe.ReadBusinessError(string.Empty));
        Assert.Null(SecretProbe.ReadBusinessError("   "));
    }

    [Fact]
    public void ReadBusinessError_不是JSON_返回null()
    {
        // 不是 JSON 就无法判定，不阻断测试。
        Assert.Null(SecretProbe.ReadBusinessError("<html>502</html>"));
    }

    [Fact]
    public void ReadBusinessError_MiniMax状态码非零_返回错误信息()
    {
        var body = """{"base_resp":{"status_code":1004,"status_msg":"invalid api key"}}""";

        var error = SecretProbe.ReadBusinessError(body);

        Assert.Equal("invalid api key", error);
    }

    [Fact]
    public void ReadBusinessError_MiniMax状态码非零但没有消息_返回状态码文本()
    {
        var body = """{"base_resp":{"status_code":1004}}""";

        Assert.Equal("status_code=1004", SecretProbe.ReadBusinessError(body));
    }

    [Fact]
    public void ReadBusinessError_MiniMax状态码为零_不算错误()
    {
        var body = """{"base_resp":{"status_code":0,"status_msg":"ok"}}""";

        Assert.Null(SecretProbe.ReadBusinessError(body));
    }

    [Fact]
    public void ReadBusinessError_MiMo错误结构_返回message()
    {
        var body = """{"error":{"message":"invalid token"}}""";

        Assert.Equal("invalid token", SecretProbe.ReadBusinessError(body));
    }

    [Fact]
    public void ReadBusinessError_success为false_返回失败文案()
    {
        var body = """{"success":false,"message":"quota exceeded"}""";

        Assert.Equal("quota exceeded", SecretProbe.ReadBusinessError(body));
    }

    [Fact]
    public void ReadBusinessError_success为false且无消息_返回兜底文案()
    {
        var body = """{"success":false}""";

        Assert.Equal("服务端返回失败。", SecretProbe.ReadBusinessError(body));
    }

    [Fact]
    public void Describe_HTTP成功且无业务错误_判为测试通过()
    {
        var text = SecretProbe.Describe(true, 200, null, """{"ok":true}""");

        Assert.Equal("测试通过：服务端已接受这个 Key。", text);
    }

    [Fact]
    public void Describe_HTTP成功但业务错误码非零_判为Key无效()
    {
        var text = SecretProbe.Describe(true, 200, null, """{"base_resp":{"status_code":1004,"status_msg":"invalid api key"}}""");

        Assert.StartsWith("Key 无效或与区域不匹配", text);
        Assert.Contains("invalid api key", text);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public void Describe_未授权_提示Key或地区不匹配(int status)
    {
        var text = SecretProbe.Describe(false, status, "forbidden", string.Empty);

        Assert.Equal("Key 无效或与地区不匹配（检查 Key 和区域设置）。", text);
    }

    [Fact]
    public void Describe_接口不存在_提示地址可能变了()
    {
        var text = SecretProbe.Describe(false, 404, "not found", string.Empty);

        Assert.Equal("接口地址不存在（该厂商可能改了地址）。", text);
    }

    [Fact]
    public void Describe_其它错误_带HTTP状态与错误信息()
    {
        var text = SecretProbe.Describe(false, 500, "server error", string.Empty);

        Assert.Contains("500", text);
        Assert.Contains("server error", text);
    }
}
