namespace NetLens.Kernel.Tests;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using Xunit;

public sealed class ByteReaderTests
{
    [Fact]
    public void Reads_BigEndianSequence()
    {
        ReadOnlySpan<byte> data = [0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0xDE];
        var reader = new ByteReader(data);
        Assert.Equal(0x12, reader.ReadU8());
        Assert.Equal<ushort>(0x3456, reader.ReadU16BE());
        Assert.Equal(0x789ABCDEu, reader.ReadU32BE());
        Assert.Equal(0, reader.Remaining);
    }

    [Fact]
    public void Reads_LittleEndian()
    {
        ReadOnlySpan<byte> data = [0x78, 0x56, 0x34, 0x12];
        var reader = new ByteReader(data);
        Assert.Equal(0x12345678u, reader.ReadU32LE());
    }

    [Fact]
    public void Underflow_ThrowsStructuredNetLensException()
    {
        var ex = Assert.Throws<NetLensException>(static () => ReadU32FromTooShortBuffer());
        Assert.Equal("kernel.byte_reader.underflow", ex.Code);
        Assert.Equal(ErrorKind.Validation, ex.Error.Kind);
    }

    private static uint ReadU32FromTooShortBuffer()
    {
        ReadOnlySpan<byte> data = [0x01, 0x02];
        var reader = new ByteReader(data);
        return reader.ReadU32BE();
    }
}
