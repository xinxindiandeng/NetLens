namespace NetLens.Modules.Proxy;

/// <summary>HTTP/2 单方向字节缓冲：追加任意分片、消费已解析字节，消费后按需压缩避免无限增长。</summary>
internal sealed class Http2ByteBuffer
{
    private const int CompactThreshold = 65536;
    private const int MinCapacity = 4096;

    private byte[] _data = [];
    private int _start;
    private int _count;

    /// <summary>尚未消费的字节。</summary>
    public ReadOnlySpan<byte> Pending => _data.AsSpan(_start, _count);

    /// <summary>尚未消费的字节数。</summary>
    public int Length => _count;

    /// <summary>追加一段连续字节。</summary>
    /// <param name="data">字节块。</param>
    public void Append(ReadOnlyMemory<byte> data)
    {
        if (data.IsEmpty)
        {
            return;
        }

        EnsureCapacity(data.Length);
        data.Span.CopyTo(_data.AsSpan(_start + _count));
        _count += data.Length;
    }

    /// <summary>消费起始处若干字节。</summary>
    /// <param name="bytes">要消费的字节数（≤ <see cref="Length"/>）。</param>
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
            return;
        }

        if (_start > CompactThreshold)
        {
            Buffer.BlockCopy(_data, _start, _data, 0, _count);
            _start = 0;
        }
    }

    private void EnsureCapacity(int extra)
    {
        if (_start + _count + extra <= _data.Length)
        {
            return;
        }

        if (_count == 0)
        {
            _start = 0;
            if (_data.Length < extra)
            {
                _data = new byte[Math.Max(extra, MinCapacity)];
            }

            return;
        }

        if (_start > 0 && _count + extra <= _data.Length)
        {
            Buffer.BlockCopy(_data, _start, _data, 0, _count);
            _start = 0;
            return;
        }

        var next = new byte[Math.Max(_data.Length * 2, _count + extra)];
        Buffer.BlockCopy(_data, _start, next, 0, _count);
        _data = next;
        _start = 0;
    }
}
