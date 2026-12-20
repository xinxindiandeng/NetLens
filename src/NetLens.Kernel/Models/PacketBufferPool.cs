namespace NetLens.Kernel.Models;

using System.Buffers;

/// <summary>基于 <see cref="ArrayPool{T}"/> 的包缓冲池，带借还统计。</summary>
public sealed class PacketBufferPool
{
    private readonly ArrayPool<byte> _pool;
    private long _rented;
    private long _returned;

    /// <summary>构造包缓冲池。</summary>
    public PacketBufferPool(int maxArrayLength = 262144)
    {
        MaxArrayLength = maxArrayLength;
        _pool = ArrayPool<byte>.Create(maxArrayLength, 64);
    }

    /// <summary>单个缓冲允许的最大长度。</summary>
    public int MaxArrayLength { get; }

    /// <summary>累计借出次数。</summary>
    public long RentedCount => Interlocked.Read(ref _rented);

    /// <summary>累计归还次数。</summary>
    public long ReturnedCount => Interlocked.Read(ref _returned);

    /// <summary>当前未归还数量（测试用于断言泄漏归零）。</summary>
    public long Outstanding => RentedCount - ReturnedCount;

    /// <summary>复制源字节并返回引用计数为 1 的缓冲。</summary>
    public PacketBuffer Rent(ReadOnlySpan<byte> source, RawPacket meta)
    {
        var size = Math.Max(source.Length, 1);
        var array = _pool.Rent(size);
        source.CopyTo(array);
        Interlocked.Increment(ref _rented);
        var original = meta.EffectiveOriginalLength;
        return new PacketBuffer(array, source.Length, Math.Max(original, source.Length), meta, this);
    }

    /// <summary>归还底层数组（由 <see cref="PacketBuffer.Release"/> 调用）。</summary>
    internal void Return(byte[] array)
    {
        Array.Clear(array);
        _pool.Return(array);
        Interlocked.Increment(ref _returned);
    }
}
