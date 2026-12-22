namespace NetLens.Services.Tests;

using NetLens.Services.Toolbox;
using Xunit;

/// <summary>协议工具箱纯函数自检：已知向量 + 非法输入的中文原因（TUL-1001）。</summary>
public sealed class ProtocolToolboxTests
{
    [Theory]
    [InlineData("TmV0TGVucw==", "NetLens")]
    [InlineData("5oqT5YyF", "抓包")]
    public void Base64_DecodesKnownVectors(string input, string expected) =>
        Assert.Contains(expected, ProtocolToolbox.Execute("base64", input), StringComparison.Ordinal);

    [Fact]
    public void Url_DecodesPercentEncoding()
    {
        var result = ProtocolToolbox.Execute("url", "%E6%8A%93%E5%8C%85");
        Assert.Contains("抓包", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Hex_RoundTripsText()
    {
        var hex = ProtocolToolbox.Execute("hex", "NetLens");
        Assert.Contains("4E 65 74 4C 65 6E 73", hex, StringComparison.Ordinal);
        Assert.Contains("NetLens", ProtocolToolbox.Execute("hex", "4E 65 74 4C 65 6E 73"), StringComparison.Ordinal);
    }

    [Fact]
    public void Checksum_MatchesRfc1071Vector()
    {
        // RFC 1071 §3 的示例字节：00 01 f2 03 f4 f5 f6 f7 → 0x220D
        var result = ProtocolToolbox.Execute("checksum", "0001 f203 f4f5 f6f7");
        Assert.Contains("0x220D", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Ipv4_ParsesFieldsAndVerifiesHeaderChecksum()
    {
        // 45 00 003c 1c46 4000 40 06 9b22 c0a80101 c0a80102：校验和补齐后应通过
        var result = ProtocolToolbox.Execute("ipv4", "4500003c1c46400040069b22c0a80101c0a80102");
        Assert.Contains("TTL：64", result, StringComparison.Ordinal);
        Assert.Contains("协议：TCP", result, StringComparison.Ordinal);
        Assert.Contains("校验通过", result, StringComparison.Ordinal);
        Assert.Contains("192.168.1.1", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Arp_ParsesRequest()
    {
        var result = ProtocolToolbox.Execute("arp", "0001080006040001a4b1c10e7d22c0a80118000000000000c0a80101");
        Assert.Contains("请求（who-has）", result, StringComparison.Ordinal);
        Assert.Contains("A4:B1:C1:0E:7D:22", result, StringComparison.Ordinal);
        Assert.Contains("192.168.1.24", result, StringComparison.Ordinal);
    }

    [Fact]
    public void DnsName_EncodesLabels()
    {
        var result = ProtocolToolbox.Execute("dnsname", "example.com");
        Assert.Contains("076578616d706c6503636f6d00", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Port_And_Suite_Lookups()
    {
        Assert.Contains("HTTPS", ProtocolToolbox.Execute("port", "443"), StringComparison.Ordinal);
        Assert.Contains("TLS_AES_128_GCM_SHA256", ProtocolToolbox.Execute("suite", "0x1301"), StringComparison.Ordinal);
        Assert.Contains("QUIC v1", ProtocolToolbox.Execute("suite", "0x00000001"), StringComparison.Ordinal);
    }

    [Fact]
    public void Json_PrettyPrints()
    {
        var result = ProtocolToolbox.Execute("json", "{\"a\":1,\"b\":[1,2]}").Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("\"a\": 1", result, StringComparison.Ordinal);
        Assert.Contains("[\n    1,", result, StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidInput_ProducesReadableChineseReason()
    {
        var hex = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("ipv4", "zz"));
        Assert.Contains("非十六进制", hex.Message, StringComparison.Ordinal);

        var shortHeader = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("ipv4", "4500"));
        Assert.Contains("至少 20 B", shortHeader.Message, StringComparison.Ordinal);

        var planned = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("doh", "example.com"));
        Assert.Contains("规划中", planned.Message, StringComparison.Ordinal);

        var unknown = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("nope", "x"));
        Assert.Contains("未知工具", unknown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Catalog_MarksImplementedAndPlannedTools()
    {
        Assert.Equal(37, ProtocolToolCatalog.All.Count);
        Assert.Equal(30, ProtocolToolCatalog.All.Count(tool => tool.Implemented));
        Assert.Equal(7, ProtocolToolCatalog.All.Count(tool => !tool.Implemented));
        Assert.All(ProtocolToolCatalog.All, tool =>
            Assert.False(string.IsNullOrWhiteSpace(tool.Name) || string.IsNullOrWhiteSpace(tool.Hint)));
    }
}
