namespace NetLens.TShark.Tests;

using NetLens.Kernel.Models;
using NetLens.Modules.TShark;
using Xunit;

/// <summary>EK JSON 解析器单测：层顺序、字段扁平化、协议映射与异常输入。</summary>
public sealed class TSharkEkParserTests
{
    private const string SampleEk = """
        {"index":{"_index":"packets-2024-01-01","_type":"doc","_score":null}}
        {"timestamp":"2024-01-01T00:00:00.000000000Z","layers":{"frame":{"frame_frame_interface_id":["1"],"frame_frame_len":["80"]},"eth":{"eth_eth_dst":"02:00:00:00:00:02","eth_eth_type":["0x0800"]},"ip":{"ip_ip_src":"10.0.0.1","ip_ip_dst":"10.0.0.2","ip_ip_flags_tree":{"ip_ip_flags_df":true}},"tcp":{"tcp_tcp_srcport":"41000","tcp_tcp_dstport":"1883"},"mqtt":{"mqtt_mqtt_contype":"3","mqtt_mqtt_topic":"sensors/temp","mqtt_mqtt_qos":"1"}}}
        """;

    [Fact]
    public void TryParse_EkOutput_ReturnsOrderedLayersAndFlattenedFields()
    {
        Assert.True(TSharkEkParser.TryParse(SampleEk, out var layers, out var error));
        Assert.Null(error);
        Assert.Equal(4, layers.Count);
        Assert.Equal("eth", layers[0].FilterName);
        Assert.Equal(ProtocolId.Ethernet, layers[0].Protocol);
        Assert.Equal("ip", layers[1].FilterName);
        Assert.Equal(ProtocolId.Ipv4, layers[1].Protocol);
        Assert.Equal("tcp", layers[2].FilterName);
        Assert.Equal("mqtt", layers[3].FilterName);
        Assert.Equal(ProtocolId.Custom, layers[3].Protocol);
        Assert.Equal("mqtt", layers[3].DisplayName);

        var ip = layers[1];
        Assert.Equal("10.0.0.1", ip.Fields.Single(field => field.FilterName == "ip_ip_src").DisplayValue);
        Assert.Equal("true", ip.Fields.Single(field => field.FilterName == "ip_ip_flags_df").DisplayValue);
        var tcp = layers[2];
        Assert.Equal("1883", tcp.Fields.Single(field => field.FilterName == "tcp_tcp_dstport").DisplayValue);
        Assert.Equal("sensors/temp", layers[3].Fields.Single(field => field.FilterName == "mqtt_mqtt_topic").DisplayValue);
        Assert.All(layers, layer => Assert.All(layer.Fields, field => Assert.Equal(0, field.Offset)));
        // frame 层被跳过（类型/时间等元数据不污染协议树）。
        Assert.DoesNotContain(layers, layer => layer.FilterName == "frame");
    }

    [Fact]
    public void TryParse_ArrayValues_AreJoinedIntoOneField()
    {
        const string ek = """
            {"layers":{"frame":{"frame_frame_len":["60"]},"tcp":{"tcp_tcp_flags":["0x0002", "0x0010"],"tcp_tcp_payload_tree":{"tcp_tcp_payload":"aGVsbG8="}},"_ws.malformed":{"_ws_malformed_raw":"00"}}}
            """;
        Assert.True(TSharkEkParser.TryParse(ek, out var layers, out _));
        Assert.Single(layers);
        Assert.Equal("tcp", layers[0].FilterName);
        var flags = layers[0].Fields.Single(field => field.FilterName == "tcp_tcp_flags");
        Assert.Equal("0x0002, 0x0010", flags.DisplayValue);
        // 下划线开头的私有层被跳过。
        Assert.DoesNotContain(layers, layer => layer.FilterName.StartsWith('_'));
    }

    [Fact]
    public void TryParse_InvalidOrEmptyInputs_ReturnFalseWithReason()
    {
        Assert.False(TSharkEkParser.TryParse(null, out var layers, out var error));
        Assert.Empty(layers);
        Assert.Contains("未输出", error, StringComparison.Ordinal);

        Assert.False(TSharkEkParser.TryParse("WARNING: something\r\nnot json", out _, out error));
        Assert.Contains("EK JSON", error, StringComparison.Ordinal);

        // 只有索引行（无 layers）→ 失败。
        Assert.False(TSharkEkParser.TryParse("""{"index":{"_index":"packets-1"}}""", out _, out error));
        Assert.Contains("layers", error, StringComparison.Ordinal);

        // layers 只有 frame/私有层 → 没有可用协议层。
        Assert.False(TSharkEkParser.TryParse("""{"layers":{"frame":{"frame_frame_len":["60"]},"_ws.malformed":{}}}""", out _, out error));
        Assert.Contains("可用的协议层", error, StringComparison.Ordinal);
    }

    [Fact]
    public void TryParse_SkipsWarningLinesBeforeValidDataLine()
    {
        const string output = "tshark: some notice\r\n{\"layers\":{\"ip\":{\"ip_ip_src\":\"1.1.1.1\"}}}\r\n";
        Assert.True(TSharkEkParser.TryParse(output, out var layers, out _));
        Assert.Single(layers);
        Assert.Equal(ProtocolId.Ipv4, layers[0].Protocol);
    }

    [Fact]
    public void TryParse_UnorderedLayers_AreReorderedByFrameProtocols()
    {
        // 实测 tshark 5.0 EK：layers 属性顺序为 tcp、mqtt、ip、frame、eth，协议栈顺序只体现在 frame.frame_protocols。
        const string ek = """
            {"layers":{"tcp":{"tcp_tcp_dstport":"1883"},"mqtt":{"mqtt_mqtt_msgtype":"1"},"ip":{"ip_ip_src":"192.0.2.10"},"frame":{"frame_frame_protocols":"eth:ethertype:ip:tcp:mqtt","frame_frame_len":"68"},"eth":{"eth_eth_type":"0x0800"}}}
            """;
        Assert.True(TSharkEkParser.TryParse(ek, out var layers, out var error));
        Assert.Null(error);
        Assert.Equal("eth,ip,tcp,mqtt", string.Join(",", layers.Select(layer => layer.FilterName)));

        // 协议链含 ssl 而层名为 tls 时视为同一层参与排序。
        const string tls = """
            {"layers":{"tls":{"tls_tls_version":"0x0303"},"tcp":{"tcp_tcp_dstport":"443"},"frame":{"frame_frame_protocols":"eth:ethertype:ip:tcp:ssl"}}}
            """;
        Assert.True(TSharkEkParser.TryParse(tls, out var tlsLayers, out _));
        Assert.Equal("tcp,tls", string.Join(",", tlsLayers.Select(layer => layer.FilterName)));
    }
}
