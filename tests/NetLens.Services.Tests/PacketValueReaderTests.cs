namespace NetLens.Services.Tests;

using NetLens.Services.Values;
using Xunit;

/// <summary>取值器纯逻辑自检（§26.4.8 从封包取值：大端解释、越界给可用范围、长度不支持给支持集合）。</summary>
public sealed class PacketValueReaderTests
{
    [Fact]
    public void Integer_ReadsBigEndian_AndShowsHex()
    {
        var read = PacketValueReader.Read([0x01, 0x02, 0xFF], 0, 2, PacketValueKind.Integer);

        Assert.Equal("258 (0x102)", read.Display);
        Assert.Equal("258", read.CopyText);

        var single = PacketValueReader.Read([0x7F], 0, 1, PacketValueKind.Integer);
        Assert.Equal("127 (0x7F)", single.Display);
    }

    [Fact]
    public void Float_ReadsIeee754BigEndian()
    {
        var read = PacketValueReader.Read([0x3F, 0xC0, 0x00, 0x00], 0, 4, PacketValueKind.Float);

        Assert.Equal("1.5", read.Display);
        Assert.Equal("1.5", read.CopyText);
    }

    [Fact]
    public void ByteArray_ShowsHex_AndTruncatesLongDisplay()
    {
        var shortRead = PacketValueReader.Read([0xDE, 0xAD, 0xBE, 0xEF], 1, 2, PacketValueKind.ByteArray);
        Assert.Equal("AD BE", shortRead.Display);
        Assert.Equal("AD BE", shortRead.CopyText);

        var bytes = Enumerable.Range(0, 40).Select(value => (byte)value).ToArray();
        var longRead = PacketValueReader.Read(bytes, 0, bytes.Length, PacketValueKind.ByteArray);
        Assert.Contains("共 40 字节", longRead.Display, StringComparison.Ordinal);
        Assert.DoesNotContain("…", longRead.CopyText, StringComparison.Ordinal);
        Assert.Equal(40 * 3 - 1, longRead.CopyText.Length);
    }

    [Fact]
    public void Text_DecodesUtf8()
    {
        var read = PacketValueReader.Read("NetLens ✓"u8.ToArray(), 0, "NetLens ✓"u8.Length, PacketValueKind.Text);

        Assert.Equal("NetLens ✓", read.CopyText);
        Assert.Equal("NetLens ✓", read.Display);
    }

    [Fact]
    public void OutOfRange_ReportsUsableRange()
    {
        var ex = Assert.Throws<FormatException>(() => PacketValueReader.Read(new byte[10], 8, 4, PacketValueKind.Integer));

        Assert.Contains("越界", ex.Message, StringComparison.Ordinal);
        Assert.Contains("可用范围 0–9", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidLengthOrOffset_ReportsChineseReason()
    {
        Assert.Contains(
            "整数只支持 1 / 2 / 4 / 8 字节",
            Assert.Throws<FormatException>(() => PacketValueReader.Read(new byte[8], 0, 3, PacketValueKind.Integer)).Message,
            StringComparison.Ordinal);
        Assert.Contains(
            "浮点只支持 4 / 8 字节",
            Assert.Throws<FormatException>(() => PacketValueReader.Read(new byte[8], 0, 2, PacketValueKind.Float)).Message,
            StringComparison.Ordinal);
        Assert.Contains(
            "长度必须 ≥ 1 字节",
            Assert.Throws<FormatException>(() => PacketValueReader.Read(new byte[8], 0, 0, PacketValueKind.Text)).Message,
            StringComparison.Ordinal);
        Assert.Contains(
            "偏移不能为负",
            Assert.Throws<FormatException>(() => PacketValueReader.Read(new byte[8], -1, 1, PacketValueKind.Text)).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ReadFromHex_AcceptsSeparators_AndRejectsEmpty()
    {
        var read = PacketValueReader.ReadFromHex("48 65 6C 6C 6F", 0, 5, PacketValueKind.Text);
        Assert.Equal("Hello", read.CopyText);

        var ex = Assert.Throws<FormatException>(() => PacketValueReader.ReadFromHex("  ", 0, 1, PacketValueKind.Text));
        Assert.Contains("没有可用字节", ex.Message, StringComparison.Ordinal);
    }
}
