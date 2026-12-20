namespace NetLens.Kernel.Tests;

using NetLens.Kernel.Binary;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using Xunit;

public sealed class HexFormatTests
{
    [Fact]
    public void ToHex_TwoDigitsPerByte_GroupedByEight()
    {
        ReadOnlySpan<byte> bytes = [0x00, 0x01, 0x0A, 0xFF, 0x10, 0x20, 0x30, 0x40, 0x50];
        var hex = HexFormat.ToHex(bytes, upperCase: true);
        Assert.Equal("00 01 0A FF 10 20 30 40  50", hex);
    }

    [Fact]
    public void ToHex_Empty_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, HexFormat.ToHex(ReadOnlySpan<byte>.Empty));
    }

    [Fact]
    public void ToText_AutoFallsBackToLatin1_WhenInvalidUtf8()
    {
        ReadOnlySpan<byte> bytes = [0x41, 0xFF, 0x42];
        var text = HexFormat.ToText(bytes, ByteTextEncoding.Auto, out var printable, out var fallback);
        Assert.True(fallback);
        Assert.Equal(3, printable);
        Assert.Equal("A\u00FFB", text);
    }

    [Fact]
    public void ToText_Utf8MultiByte_ConsumesFollowingCells()
    {
        ReadOnlySpan<byte> bytes = [0x41, 0xE4, 0xB8, 0xAD, 0x42];
        var text = HexFormat.ToText(bytes, ByteTextEncoding.Auto, out var printable, out var fallback);
        Assert.False(fallback);
        Assert.Equal(3, printable);
        Assert.Equal('A', text[0]);
        Assert.Equal('中', text[1]);
        Assert.Equal(' ', text[2]);
        Assert.Equal(' ', text[3]);
        Assert.Equal('B', text[4]);
    }

    [Fact]
    public void ColumnHeaders_TextColumnReflectsFallback()
    {
        var headers = HexFormat.ColumnHeaders(ByteTextEncoding.Auto, "Latin-1", fallback: true);
        Assert.Equal("偏移", headers.Offset);
        Assert.Contains("回退", headers.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ToCArray_FormatsHexLiterals()
    {
        ReadOnlySpan<byte> bytes = [0x01, 0xAB];
        var text = HexFormat.ToCArray(bytes, perLine: 12);
        Assert.Contains("0x01, 0xab", text, StringComparison.Ordinal);
    }
}
