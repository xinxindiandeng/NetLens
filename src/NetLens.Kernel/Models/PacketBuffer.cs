namespace NetLens.Kernel.Models;

/// <summary>引用计数池化包缓冲（零拷贝）；<see cref="Dispose"/> 等价于一次 <see cref="Release"/>。</summary>
public sealed class PacketBuffer : IDisposable
{
    private readonly byte[] _rented;
    private readonly PacketBufferPool? _pool;
    private int _refCount;
    private bool _returned;

    internal PacketBuffer(
        byte[] rented,
        int capturedLength,
        int originalLength,
        RawPacket meta,
        PacketBufferPool? pool)
    {
        _rented = rented;
        _pool = pool;
        CapturedLength = capturedLength;
        OriginalLength = originalLength;
        Timestamp = meta.Timestamp;
        InterfaceId = meta.InterfaceId;
        LinkType = unchecked((ushort)meta.LinkType);
        SourceKind = meta.SourceKind;
        Direction = meta.Direction;
        IsPooled = pool is not null;
        _refCount = 1;
    }

    /// <summary>包标识（由处理管线在租用后赋值，供下游记录关联）。</summary>
    public long Id { get; set; }

    /// <summary>有效字节（只读视图）。</summary>
    public ReadOnlyMemory<byte> Memory => _rented.AsMemory(0, CapturedLength);

    /// <summary>线上原始长度。</summary>
    public int OriginalLength { get; }

    /// <summary>实际捕获长度。</summary>
    public int CapturedLength { get; }

    /// <summary>抓包时间戳。</summary>
    public DateTimeOffset Timestamp { get; }

    /// <summary>接口标识。</summary>
    public int InterfaceId { get; }

    /// <summary>链路层类型（DLT，1 = Ethernet）。</summary>
    public ushort LinkType { get; }

    /// <summary>抓包源类型。</summary>
    public CaptureSourceKind SourceKind { get; }

    /// <summary>方向。</summary>
    public PacketDirection Direction { get; }

    /// <summary>是否来自对象池。</summary>
    public bool IsPooled { get; }

    /// <summary>是否被 snaplen 截断。</summary>
    public bool IsTruncated => CapturedLength < OriginalLength;

    /// <summary>当前引用计数（诊断/测试用）。</summary>
    public int RefCount => Volatile.Read(ref _refCount);

    /// <summary>增加引用计数；已释放的缓冲不可再 Retain。</summary>
    public void Retain()
    {
        if (Interlocked.Increment(ref _refCount) <= 1)
        {
            Interlocked.Decrement(ref _refCount);
            throw new ObjectDisposedException(nameof(PacketBuffer));
        }
    }

    /// <summary>释放一次引用；归零时归还池并清空内容。</summary>
    public void Release()
    {
        if (Interlocked.Decrement(ref _refCount) > 0)
        {
            return;
        }

        if (Interlocked.Exchange(ref _returned, true))
        {
            return;
        }

        if (_pool is not null)
        {
            _pool.Return(_rented);
        }
        else
        {
            Array.Clear(_rented);
        }
    }

    /// <inheritdoc />
    public void Dispose() => Release();
}
