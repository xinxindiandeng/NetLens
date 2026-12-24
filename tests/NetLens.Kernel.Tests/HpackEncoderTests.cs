namespace NetLens.Kernel.Tests;

using NetLens.Kernel.Http2;
using Xunit;

/// <summary>HPACK 编解码（<see cref="HpackEncoder"/> / <see cref="HpackDecoder"/>）：静态表索引、无索引字面量、变长整数/长度、非 ASCII 值与往返一致。</summary>
public sealed class HpackEncoderTests
{
    [Fact]
    public void Encode_UsesStaticTableIndexForExactMatches()
    {
        var block = HpackEncoder.Encode(
        [
            (":method", "GET"),
            (":scheme", "https"),
            (":path", "/"),
            (":status", "200"),
        ]);

        Assert.Equal(new byte[] { 0x82, 0x87, 0x84, 0x88 }, block);
        var decoded = new HpackDecoder().Decode(block);
        Assert.Equal(new[] { (":method", "GET"), (":scheme", "https"), (":path", "/"), (":status", "200") }, decoded);
    }

    [Fact]
    public void Encode_UsesIndexedNameLiteral_AndLiteralWithNewName()
    {
        var block = HpackEncoder.Encode(
        [
            ("content-type", "text/plain"),
            ("x-custom", "a"),
        ]);

        // content-type 静态表索引 31（4 位前缀溢出续字节 0x10），随后是 10 字节值；x-custom 为「新名」字面量（0x00）。
        Assert.Equal(0x0F, block[0]);
        Assert.Equal(0x10, block[1]);
        Assert.Equal(10, block[2]);
        Assert.Equal((byte)'t', block[3]);
        Assert.Equal(0x00, block[13]);
        Assert.Equal(8, block[14]);
        Assert.Equal((byte)'x', block[15]);

        var decoded = new HpackDecoder().Decode(block);
        Assert.Equal(new[] { ("content-type", "text/plain"), ("x-custom", "a") }, decoded);
    }

    [Fact]
    public void Encode_EmptyList_ReturnsEmptyBlock()
    {
        var block = HpackEncoder.Encode([]);
        Assert.Empty(block);
        Assert.Empty(new HpackDecoder().Decode(block));
    }

    [Fact]
    public void Encode_LongValue_UsesVarIntLengthPrefix()
    {
        var value = new string('a', 300);
        var block = HpackEncoder.Encode([("content-type", value)]);

        // 名称索引 31（0x0F 0x10）+ 字符串长度 300（7 位前缀：0x7F，续字节 300-127=173 → 0xAD 0x01）+ 300 字节值。
        Assert.Equal(0x0F, block[0]);
        Assert.Equal(0x10, block[1]);
        Assert.Equal(0x7F, block[2]);
        Assert.Equal(0xAD, block[3]);
        Assert.Equal(0x01, block[4]);
        Assert.Equal(2 + 3 + 300, block.Length);

        var decoded = new HpackDecoder().Decode(block);
        Assert.Equal("content-type", decoded[0].Name);
        Assert.Equal(value, decoded[0].Value);
    }

    [Fact]
    public void Encode_RoundTripsNonAsciiValues_AndPreservesDuplicatesAndOrder()
    {
        var headers = new List<(string Name, string Value)>
        {
            (":status", "200"),
            ("set-cookie", "a=1"),
            ("set-cookie", "b=2"),
            ("x-note", "中文-值"),
            ("x-empty", string.Empty),
        };

        var decoded = new HpackDecoder().Decode(HpackEncoder.Encode(headers));
        Assert.Equal(headers, decoded);
    }
}
