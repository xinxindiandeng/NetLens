namespace NetLens.Services.Tests;

using NetLens.Services.Toolbox;
using Xunit;

/// <summary>协议工具箱分析类工具自检：DoH 构造、序列号分析、流重组、QUIC CID、Protobuf、gRPC 与解码草稿（TUL-1001）。</summary>
public sealed class ProtocolToolboxAnalysisTests
{
    [Fact]
    public void Doh_BuildsQueryPacketAndUrl_WithoutNetwork()
    {
        var result = ProtocolToolbox.Execute("doh", "example.com");
        Assert.Contains("DoH 请求构造（RFC 8484 · 本地生成示例，不发起任何网络请求）", result, StringComparison.Ordinal);
        Assert.Contains("域名：example.com    查询类型：A（1）", result, StringComparison.Ordinal);
        Assert.Contains("DNS 查询报文（29 B）", result, StringComparison.Ordinal);
        Assert.Contains("07 65 78 61 6D 70 6C 65 03 63 6F 6D 00 00 01 00 01", result, StringComparison.Ordinal);
        Assert.Contains("GET URL：https://dns.google/dns-query?dns=", result, StringComparison.Ordinal);
        Assert.Contains("请求头：accept: application/dns-message", result, StringComparison.Ordinal);

        var url = result.Split('\n').Single(line => line.StartsWith("GET URL：", StringComparison.Ordinal))["GET URL：https://dns.google/dns-query?dns=".Length..].Trim();
        var wire = DecodeBase64Url(url);
        Assert.Equal(29, wire.Length);
        Assert.Equal(0x00, wire[0]);
        Assert.Equal(0x00, wire[1]);
        Assert.Equal(0x01, wire[2]);
        Assert.Equal(0x01, wire[5]);

        var aaaa = ProtocolToolbox.Execute("doh", "example.com AAAA");
        Assert.Contains("查询类型：AAAA（28）", aaaa, StringComparison.Ordinal);
        Assert.EndsWith("00 1C 00 01", aaaa.Split('\n').Single(line => line.StartsWith("DNS 查询报文", StringComparison.Ordinal)).Trim(), StringComparison.Ordinal);

        var numeric = ProtocolToolbox.Execute("doh", "example.com 16");
        Assert.Contains("查询类型：TXT（16）", numeric, StringComparison.Ordinal);

        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("doh", string.Empty));
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("doh", "example.com AAAA extra"));
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("doh", "example..com"));
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("doh", "例子.com"));
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("doh", "example.com NOPE"));
    }

    [Fact]
    public void Seq_ClassifiesInOrderOutOfOrderRetransmitOverlapAndWindow()
    {
        var inOrder = ProtocolToolbox.Execute("seq", "300 200 300 1000");
        Assert.Contains("判定：按序到达", inOrder, StringComparison.Ordinal);
        Assert.Contains("下一期望序号：500", inOrder, StringComparison.Ordinal);

        var zeroLength = ProtocolToolbox.Execute("seq", "300 0 300");
        Assert.Contains("零长度段", zeroLength, StringComparison.Ordinal);
        Assert.Contains("下一期望序号：300", zeroLength, StringComparison.Ordinal);

        var outOfOrder = ProtocolToolbox.Execute("seq", "400 100 300 1000");
        Assert.Contains("判定：乱序（前方缺 100 B：300–399）", outOfOrder, StringComparison.Ordinal);
        Assert.Contains("接收窗口：段完全落在窗口内", outOfOrder, StringComparison.Ordinal);
        Assert.Contains("下一期望序号：300（等待缺口补齐后再前移）", outOfOrder, StringComparison.Ordinal);

        var windowTail = ProtocolToolbox.Execute("seq", "1200 200 300 1000");
        Assert.Contains("段尾超出窗口 100 B", windowTail, StringComparison.Ordinal);

        var windowStart = ProtocolToolbox.Execute("seq", "1350 50 300 1000");
        Assert.Contains("段起点已超出窗口", windowStart, StringComparison.Ordinal);

        var retransmit = ProtocolToolbox.Execute("seq", "100 100 300");
        Assert.Contains("判定：完全重传", retransmit, StringComparison.Ordinal);
        Assert.Contains("下一期望序号：300（不变）", retransmit, StringComparison.Ordinal);

        var partial = ProtocolToolbox.Execute("seq", "250 100 300");
        Assert.Contains("判定：部分重叠（前 50 B 为已接收重传，新增 50 B）", partial, StringComparison.Ordinal);
        Assert.Contains("下一期望序号：350", partial, StringComparison.Ordinal);

        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("seq", "1 2"));
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("seq", "a b c"));
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("seq", "-1 2 3"));
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("seq", "1 2 3 4 5"));
    }

    [Fact]
    public void Stream_ReassemblesSegments_WithOverlapGapAndRetransmit()
    {
        var result = ProtocolToolbox.Execute("stream", "100 48656c6c6f\n107 6f726c64\n103 6c6f2057");
        Assert.Contains("分段：3 段 · 去重后 11 B", result, StringComparison.Ordinal);
        Assert.Contains("重叠 2 B", result, StringComparison.Ordinal);
        Assert.Contains("缺口：无（分段连续）", result, StringComparison.Ordinal);
        Assert.Contains("重叠/重传：1 处", result, StringComparison.Ordinal);
        Assert.Contains("48 65 6C 6C 6F 20 57 6F 72 6C 64", result, StringComparison.Ordinal);
        Assert.Contains("文本预览（缺口显示 ?）：Hello World", result, StringComparison.Ordinal);

        var gap = ProtocolToolbox.Execute("stream", "100 4142\n110 4344");
        Assert.Contains("缺口：1 处 → 102–109（8 B）", gap, StringComparison.Ordinal);
        Assert.Contains("文本预览（缺口显示 ?）：AB????????CD", gap, StringComparison.Ordinal);

        var retransmit = ProtocolToolbox.Execute("stream", "100 4142\n100 4142");
        Assert.Contains("重传（整段已接收）", retransmit, StringComparison.Ordinal);
        Assert.Contains("分段：2 段 · 去重后 2 B", retransmit, StringComparison.Ordinal);

        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("stream", string.Empty));
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("stream", "100"));
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("stream", "abc 4142"));
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("stream", "100 41\n2000000 42"));
    }

    [Fact]
    public void Cid_ParsesSinglePairAndLongHeader()
    {
        var single = ProtocolToolbox.Execute("cid", "8394c8f03e515708");
        Assert.Contains("CID：长度 8 B · 83 94 C8 F0 3E 51 57 08", single, StringComparison.Ordinal);
        Assert.Contains("Base64URL=g5TI8D5RVwg", single, StringComparison.Ordinal);

        var pair = ProtocolToolbox.Execute("cid", "8394c8f03e515708 01020304");
        Assert.Contains("DCID：长度 8 B", pair, StringComparison.Ordinal);
        Assert.Contains("SCID：长度 4 B · 01 02 03 04", pair, StringComparison.Ordinal);

        var longHeader = ProtocolToolbox.Execute("cid", "c300000001088394c8f03e5157080401020304");
        Assert.Contains("长包头（Long Header）· 类型=Initial", longHeader, StringComparison.Ordinal);
        Assert.Contains("版本：0x00000001（QUIC v1（RFC 9000））", longHeader, StringComparison.Ordinal);
        Assert.Contains("DCID：长度 8 B", longHeader, StringComparison.Ordinal);
        Assert.Contains("SCID：长度 4 B · 01 02 03 04", longHeader, StringComparison.Ordinal);
        Assert.Contains("Initial / 0-RTT 由客户端 → 服务端", longHeader, StringComparison.Ordinal);

        var v2 = ProtocolToolbox.Execute("cid", "f16b3343cf040102030408aabbccddeeff0011");
        Assert.Contains("QUIC v2（RFC 9369）", v2, StringComparison.Ordinal);
        Assert.Contains("类型=Retry", v2, StringComparison.Ordinal);

        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("cid", "00112233445566778899aabbccddeeff0011223344"));
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("cid", "zz"));
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("cid", "c30000000108aabb"));
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("cid", "a b c"));
    }

    [Fact]
    public void Pb_DecodesVarintLengthDelimitedFixedAndNested()
    {
        var result = ProtocolToolbox.Execute("pb", "089601120568656c6c6f1d01000000210200000000000000");
        Assert.Contains("字段 #1 · 偏移 0x00 · varint · 值 150", result, StringComparison.Ordinal);
        Assert.Contains("字段 #2 · 偏移 0x03 · length-delimited · 5 B · 文本 \"hello\"", result, StringComparison.Ordinal);
        Assert.Contains("字段 #3 · 偏移 0x0A · fixed32 · 值 0x00000001（1）", result, StringComparison.Ordinal);
        Assert.Contains("字段 #4 · 偏移 0x0F · fixed64 · 值 0x0000000000000002（2）", result, StringComparison.Ordinal);
        Assert.Contains("字段数：4 · 输入 24 B", result, StringComparison.Ordinal);

        var nested = ProtocolToolbox.Execute("pb", "2a0408011002");
        Assert.Contains("字段 #5 · 偏移 0x00 · length-delimited · 4 B · 嵌套消息：", nested, StringComparison.Ordinal);
        Assert.Contains("  字段 #1 · 偏移 0x02 · varint · 值 1", nested, StringComparison.Ordinal);
        Assert.Contains("  字段 #2 · 偏移 0x04 · varint · 值 2", nested, StringComparison.Ordinal);

        var truncated = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("pb", "08"));
        Assert.Contains("被截断", truncated.Message, StringComparison.Ordinal);
        var tooLong = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("pb", "120568"));
        Assert.Contains("超过剩余 1 B", tooLong.Message, StringComparison.Ordinal);
        var zeroField = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("pb", "0001"));
        Assert.Contains("字段号 0 非法", zeroField.Message, StringComparison.Ordinal);
        var badWire = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("pb", "0e"));
        Assert.Contains("wire type 6 非法", badWire.Message, StringComparison.Ordinal);
        var group = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("pb", "0b"));
        Assert.Contains("已废弃的组类型", group.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Grpc_ParsesMultipleFrames_AndRejectsTruncated()
    {
        var result = ProtocolToolbox.Execute("grpc", "000000000568656c6c6f01000000020801");
        Assert.Contains("帧 #1 · 偏移 0x00 · 压缩=否 · 长度=5 B", result, StringComparison.Ordinal);
        Assert.Contains("  载荷文本：hello", result, StringComparison.Ordinal);
        Assert.Contains("帧 #2 · 偏移 0x0A · 压缩=是 · 长度=2 B", result, StringComparison.Ordinal);
        Assert.Contains("  载荷 Hex：08 01", result, StringComparison.Ordinal);
        Assert.Contains("合计：2 帧 · 载荷 7 B · 输入 17 B", result, StringComparison.Ordinal);

        var empty = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("grpc", "00"));
        Assert.Contains("至少 5 B", empty.Message, StringComparison.Ordinal);
        var truncated = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("grpc", "000000000568656c"));
        Assert.Contains("剩余仅 3 B", truncated.Message, StringComparison.Ordinal);
        var badFlag = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("grpc", "0200000000"));
        Assert.Contains("压缩标志只能是 0 或 1", badFlag.Message, StringComparison.Ordinal);
        var trailing = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("grpc", "0000000000 0000"));
        Assert.Contains("不足 5 B 帧头", trailing.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Script_GeneratesReadOnlyDraft_AndValidatesTable()
    {
        var result = ProtocolToolbox.Execute("script", "0 2 u16 length\n2 1 u8 flags\n3 4 bytes session");
        Assert.Contains("# 解码草稿（只读 · 由字段偏移表生成，不执行）", result, StringComparison.Ordinal);
        Assert.Contains("# 字段 3 个 · 覆盖 0x00–0x06（7 B）", result, StringComparison.Ordinal);
        Assert.Contains("# 未覆盖区间：无", result, StringComparison.Ordinal);
        Assert.Contains("fields[\"length\"] = int.from_bytes(buf[0:2], \"big\")", result, StringComparison.Ordinal);
        Assert.Contains("fields[\"flags\"] = buf[2]", result, StringComparison.Ordinal);
        Assert.Contains("fields[\"session\"] = buf[3:7].hex()", result, StringComparison.Ordinal);
        Assert.Contains("return fields", result, StringComparison.Ordinal);

        var gap = ProtocolToolbox.Execute("script", "0 1 u8 a\n4 2 u16le b");
        Assert.Contains("# 未覆盖区间：0x01–0x03（3 B）", gap, StringComparison.Ordinal);
        Assert.Contains("fields[\"b\"] = int.from_bytes(buf[4:6], \"little\")", gap, StringComparison.Ordinal);

        var overlap = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("script", "0 2 u16 a\n1 1 u8 b"));
        Assert.Contains("字段重叠", overlap.Message, StringComparison.Ordinal);
        var badLength = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("script", "0 3 u16 a"));
        Assert.Contains("长度必须为 2 B", badLength.Message, StringComparison.Ordinal);
        var badType = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("script", "0 1 xyz a"));
        Assert.Contains("不支持的字段类型", badType.Message, StringComparison.Ordinal);
        var duplicate = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("script", "0 1 u8 a\n1 1 u8 a"));
        Assert.Contains("字段名重复", duplicate.Message, StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("script", string.Empty));
    }

    private static byte[] DecodeBase64Url(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + ((4 - (padded.Length % 4)) % 4), '=');
        return Convert.FromBase64String(padded);
    }
}
