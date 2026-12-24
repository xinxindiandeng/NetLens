namespace NetLens.WeChat.Tests;

using NetLens.Kernel.WeChat;
using NetLens.Modules.WeChat;
using Xunit;

/// <summary>代码解码（F322）：只做文本级格式化，不改语义、不执行。</summary>
public sealed class MiniProgramDecoderTests
{
    [Fact]
    public void Decode_Json_ReindentsAndKeepsOrder()
    {
        var decoded = MiniProgramDecoder.Decode("app.json", MiniProgramFileKind.Json, "{\"a\":1,\"b\":[1,2]}");

        Assert.True(decoded.Formatted);
        Assert.Contains("\"a\": 1", decoded.Text, StringComparison.Ordinal);
        Assert.Contains("\"b\": [", decoded.Text, StringComparison.Ordinal);
        Assert.True(decoded.Text.IndexOf("\"a\"", StringComparison.Ordinal) < decoded.Text.IndexOf("\"b\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Decode_Json_WithCommentsStillParses()
    {
        var decoded = MiniProgramDecoder.Decode("app.json", MiniProgramFileKind.Json, "{\n// 注释\n\"a\":1,\n}");

        Assert.True(decoded.Formatted);
        Assert.Null(decoded.Notice);
    }

    [Fact]
    public void Decode_InvalidJson_KeepsOriginalWithNotice()
    {
        const string original = "{ 不是 json }";
        var decoded = MiniProgramDecoder.Decode("app.json", MiniProgramFileKind.Json, original);

        Assert.False(decoded.Formatted);
        Assert.Equal(original, decoded.Text);
        Assert.NotNull(decoded.Notice);
    }

    [Fact]
    public void Decode_Wxml_IndentsByTagAndKeepsBinding()
    {
        var decoded = MiniProgramDecoder.Decode(
            "pages/index/index.wxml",
            MiniProgramFileKind.Wxml,
            "<view class=\"a\"><text>{{ a < b }}</text><image src=\"x\"/></view>");

        var expected = string.Join(
            "\r\n",
            "<view class=\"a\">",
            "  <text>",
            "    {{ a < b }}",
            "  </text>",
            "  <image src=\"x\"/>",
            "</view>");
        Assert.Equal(expected, decoded.Text);
    }

    [Fact]
    public void Decode_Wxss_IndentsBlocks()
    {
        var decoded = MiniProgramDecoder.Decode("app.wxss", MiniProgramFileKind.Wxss, ".a{color:red;}");

        Assert.Equal(".a{\r\n  color:red;\r\n}", decoded.Text);
    }

    [Fact]
    public void Decode_JavaScript_ReturnsOriginalWithNotice()
    {
        const string original = "var a=1;";
        var decoded = MiniProgramDecoder.Decode("app.js", MiniProgramFileKind.JavaScript, original);

        Assert.False(decoded.Formatted);
        Assert.Equal(original, decoded.Text);
        Assert.NotNull(decoded.Notice);
    }

    [Fact]
    public void Decode_Binary_ReturnsEmptyWithNotice()
    {
        var content = new MiniProgramFileContent("logo.png", MiniProgramFileKind.Image, IsText: false, Text: string.Empty, Truncated: false, SizeBytes: 12, Sha256: "x");
        var decoded = MiniProgramDecoder.Decode(content);

        Assert.Equal(string.Empty, decoded.Text);
        Assert.False(decoded.Formatted);
        Assert.NotNull(decoded.Notice);
    }
}
