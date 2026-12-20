namespace NetLens.Kernel.Primitives;

using System.Buffers.Binary;
using NetLens.Kernel.Errors;

/// <summary>零分配字节写入器：用于构造帧/包与回填字段。</summary>
public ref struct ByteWriter
{
    private readonly Span<byte> _buffer;
    private int _written;

    /// <summary>在目标缓冲区上构造写入器。</summary>
    public ByteWriter(Span<byte> buffer)
    {
        _buffer = buffer;
        _written = 0;
    }

    /// <summary>已写入字节数。</summary>
    public readonly int Written => _written;

    /// <summary>剩余可写字节数。</summary>
    public readonly int Remaining => _buffer.Length - _written;

    /// <summary>写入 1 字节。</summary>
    public void WriteU8(byte value)
    {
        Ensure(1);
        _buffer[_written++] = value;
    }

    /// <summary>写入大端 16 位无符号整数。</summary>
    public void WriteU16BE(ushort value)
    {
        Ensure(2);
        BinaryPrimitives.WriteUInt16BigEndian(_buffer.Slice(_written, 2), value);
        _written += 2;
    }

    /// <summary>写入大端 32 位无符号整数。</summary>
    public void WriteU32BE(uint value)
    {
        Ensure(4);
        BinaryPrimitives.WriteUInt32BigEndian(_buffer.Slice(_written, 4), value);
        _written += 4;
    }

    /// <summary>写入大端 64 位无符号整数。</summary>
    public void WriteU64BE(ulong value)
    {
        Ensure(8);
        BinaryPrimitives.WriteUInt64BigEndian(_buffer.Slice(_written, 8), value);
        _written += 8;
    }

    /// <summary>写入原始字节序列。</summary>
    public void WriteBytes(ReadOnlySpan<byte> value)
    {
        Ensure(value.Length);
        value.CopyTo(_buffer.Slice(_written));
        _written += value.Length;
    }

    /// <summary>回填指定偏移处的大端 32 位整数（如长度/校验和占位）。</summary>
    public void PatchU32BE(int offset, uint value)
    {
        if (offset < 0 || offset + 4 > _buffer.Length)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "kernel.byte_writer.patch_oob", "回填偏移越界。"));
        }

        BinaryPrimitives.WriteUInt32BigEndian(_buffer.Slice(offset, 4), value);
    }

    private readonly void Ensure(int count)
    {
        if (count < 0 || _written + count > _buffer.Length)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "kernel.byte_writer.overflow", "字节写入越界：缓冲区空间不足。"));
        }
    }
}
