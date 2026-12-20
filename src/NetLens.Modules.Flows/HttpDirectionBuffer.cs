namespace NetLens.Modules.Flows;

/// <summary>单方向 HTTP 字节缓冲：追加、消费并跟踪当前消息起始时间（仅拼装器内部使用）。</summary>
internal sealed class HttpDirectionBuffer
{
    private byte[] _data = [];
    private int _start;
    private int _count;
    private DateTimeOffset? _messageStartedAt;

    /// <summary>尚未消费的字节。</summary>
    public ReadOnlyMemory<byte> Pending => _data.AsMemory(_start, _count);

    /// <summary>最近一次追加的时间戳。</summary>
    public DateTimeOffset LastAt { get; private set; }

    /// <summary>当前待解析消息首字节到达时间（无待解析消息时取 <see cref="LastAt"/>）。</summary>
    public DateTimeOffset MessageStartedAt => _messageStartedAt ?? LastAt;

    /// <summary>追加一段连续字节。</summary>
    public void Append(ReadOnlyMemory<byte> data, DateTimeOffset timestamp)
    {
        if (data.IsEmpty)
        {
            return;
        }

        if (_count == 0)
        {
            _messageStartedAt = timestamp;
        }

        LastAt = timestamp;
        EnsureCapacity(data.Length);
        data.Span.CopyTo(_data.AsSpan(_start + _count));
        _count += data.Length;
    }

    /// <summary>消费起始处若干字节。</summary>
    public void Consume(int bytes)
    {
        if (bytes <= 0)
        {
            return;
        }

        _start += bytes;
        _count -= bytes;
        if (_count <= 0)
        {
            _start = 0;
            _count = 0;
            _messageStartedAt = null;
            return;
        }

        if (_start > 65536)
        {
            Buffer.BlockCopy(_data, _start, _data, 0, _count);
            _start = 0;
        }
    }

    /// <summary>清空缓冲。</summary>
    public void Clear()
    {
        _start = 0;
        _count = 0;
        _messageStartedAt = null;
    }

    private void EnsureCapacity(int additional)
    {
        var needed = _start + _count + additional;
        if (needed <= _data.Length)
        {
            return;
        }

        if (_start > 0)
        {
            Buffer.BlockCopy(_data, _start, _data, 0, _count);
            _start = 0;
            needed = _count + additional;
            if (needed <= _data.Length)
            {
                return;
            }
        }

        Array.Resize(ref _data, Math.Max(needed, Math.Max(256, _data.Length * 2)));
    }
}
