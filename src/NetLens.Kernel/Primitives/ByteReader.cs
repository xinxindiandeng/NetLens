namespace NetLens.Kernel.Primitives;

using System.Buffers.Binary;
using NetLens.Kernel.Errors;

/// <summary>零分配字节读取器：大端/小端显式方法，越界即抛结构化异常（调用方应先检查 <see cref="Remaining"/>）。</summary>
public ref struct ByteReader
{
    private readonly ReadOnlySpan<byte> _data;
    private int _pos;

    /// <summary>在指定数据与起始偏移上构造读取器。</summary>
    public ByteReader(ReadOnlySpan<byte> data, int offset = 0)
    {
        if (offset < 0 || offset > data.Length)
        {
            throw Underflow();
        }

        _data = data;
        _pos = offset;
    }

    /// <summary>底层完整数据。</summary>
    public readonly ReadOnlySpan<byte> Data => _data;

    /// <summary>当前读取位置（绝对偏移）。</summary>
    public readonly int Offset => _pos;

    /// <summary>数据总长度。</summary>
    public readonly int Length => _data.Length;

    /// <summary>剩余可读字节数。</summary>
    public readonly int Remaining => _data.Length - _pos;

    /// <summary>读取 1 字节。</summary>
    public byte ReadU8()
    {
        Ensure(1);
        return _data[_pos++];
    }

    /// <summary>读取大端 16 位无符号整数。</summary>
    public ushort ReadU16BE()
    {
        Ensure(2);
        var value = BinaryPrimitives.ReadUInt16BigEndian(_data.Slice(_pos, 2));
        _pos += 2;
        return value;
    }

    /// <summary>读取小端 16 位无符号整数。</summary>
    public ushort ReadU16LE()
    {
        Ensure(2);
        var value = BinaryPrimitives.ReadUInt16LittleEndian(_data.Slice(_pos, 2));
        _pos += 2;
        return value;
    }

    /// <summary>读取大端 24 位无符号整数。</summary>
    public uint ReadU24BE()
    {
        Ensure(3);
        var value = ((uint)_data[_pos] << 16) | ((uint)_data[_pos + 1] << 8) | _data[_pos + 2];
        _pos += 3;
        return value;
    }

    /// <summary>读取大端 32 位无符号整数。</summary>
    public uint ReadU32BE()
    {
        Ensure(4);
        var value = BinaryPrimitives.ReadUInt32BigEndian(_data.Slice(_pos, 4));
        _pos += 4;
        return value;
    }

    /// <summary>读取小端 32 位无符号整数。</summary>
    public uint ReadU32LE()
    {
        Ensure(4);
        var value = BinaryPrimitives.ReadUInt32LittleEndian(_data.Slice(_pos, 4));
        _pos += 4;
        return value;
    }

    /// <summary>读取大端 48 位无符号整数（如 TCP 序号相对值）。</summary>
    public ulong ReadU48BE()
    {
        Ensure(6);
        ulong value = 0;
        for (var i = 0; i < 6; i++)
        {
            value = (value << 8) | _data[_pos + i];
        }

        _pos += 6;
        return value;
    }

    /// <summary>读取大端 64 位无符号整数。</summary>
    public ulong ReadU64BE()
    {
        Ensure(8);
        var value = BinaryPrimitives.ReadUInt64BigEndian(_data.Slice(_pos, 8));
        _pos += 8;
        return value;
    }

    /// <summary>读取指定长度切片并前进。</summary>
    public ReadOnlySpan<byte> ReadSlice(int length)
    {
        Ensure(length);
        var slice = _data.Slice(_pos, length);
        _pos += length;
        return slice;
    }

    /// <summary>跳过指定字节数。</summary>
    public bool TrySkip(int count)
    {
        if (count < 0 || _pos + count > _data.Length)
        {
            return false;
        }

        _pos += count;
        return true;
    }

    /// <summary>按指定长度切片，不改变读取位置。</summary>
    public readonly ReadOnlySpan<byte> PeekSlice(int length)
    {
        if (length < 0 || _pos + length > _data.Length)
        {
            throw Underflow();
        }

        return _data.Slice(_pos, length);
    }

    private readonly void Ensure(int count)
    {
        if (count < 0 || _pos + count > _data.Length)
        {
            throw Underflow();
        }
    }

    private static NetLensException Underflow() =>
        new(new ErrorInfo(ErrorKind.Validation, "kernel.byte_reader.underflow", "字节读取越界：数据长度不足。"));
}
