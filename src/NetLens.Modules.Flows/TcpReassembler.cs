namespace NetLens.Modules.Flows;

/// <summary>
/// TCP 单向字节流重组器：以 32 位序号回绕安全的扩展序号归并乱序段、丢弃重传/重叠字节、记录缺口，
/// 并按 <c>maxBufferedBytes</c>/<c>keepTail</c> 限制保留窗口。非线程安全（由流表加锁）。
/// </summary>
public sealed class TcpReassembler
{
    private const int MaxPendingSegments = 8192;

    private readonly int _maxBufferedBytes;
    private readonly int _keepTail;
    private readonly List<PendingSegment> _pending = [];
    private readonly List<StreamGap> _gaps = [];
    private byte[] _buffer;
    private int _bufferCount;
    private bool _started;
    private long _nextExpected;
    private long _bufferStartSeq;

    /// <summary>构造重组器。</summary>
    public TcpReassembler(int maxBufferedBytes = 8 * 1024 * 1024, int keepTail = 64 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBufferedBytes, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(keepTail);
        _maxBufferedBytes = maxBufferedBytes;
        _keepTail = Math.Min(keepTail, maxBufferedBytes);
        _buffer = new byte[Math.Min(maxBufferedBytes, 4096)];
    }

    /// <summary>是否已收到首个段。</summary>
    public bool HasStarted => _started;

    /// <summary>下一个期望的扩展序号（已收到的连续数据末尾）。</summary>
    public long NextExpectedSeq => _nextExpected;

    /// <summary>当前保留的连续字节数。</summary>
    public int BufferedBytes => _bufferCount;

    /// <summary>保留窗口起始的扩展序号。</summary>
    public long BufferStartSeq => _bufferStartSeq;

    /// <summary>当前尚未填补的缺口（按序号升序）。</summary>
    public IReadOnlyList<StreamGap> Gaps => _gaps;

    /// <summary>缓存的乱序段数量。</summary>
    public int PendingSegments => _pending.Count;

    /// <summary>是否存在缺口。</summary>
    public bool HasGaps => _gaps.Count > 0;

    /// <summary>当前保留窗口内的连续字节（受缓存上限裁剪）。</summary>
    public ReadOnlyMemory<byte> Contiguous => _buffer.AsMemory(0, _bufferCount);

    /// <summary>喂入一个 TCP 段并返回本次新增的连续字节与乱序/重传/缺口标记。</summary>
    public TcpReassemblyResult Feed(TcpSegment segment)
    {
        if (!_started)
        {
            Start(segment);
        }

        if (segment.Payload.IsEmpty)
        {
            return TcpReassemblyResult.Empty;
        }

        var gapsBefore = _gaps.Count;
        var start = Extend(segment.Sequence + (segment.IsSyn ? 1u : 0u));
        var end = start + segment.Payload.Length;
        var newData = new List<ReadOnlyMemory<byte>>(1);
        var retransmission = false;
        var outOfOrder = false;

        if (end <= _nextExpected)
        {
            retransmission = true;
        }
        else if (start <= _nextExpected)
        {
            retransmission = start < _nextExpected;
            AcceptContiguous(start, segment.Payload, newData);
            DrainPending(newData);
        }
        else
        {
            outOfOrder = true;
            InsertPending(start, segment.Payload);
        }

        RebuildGaps();
        var gapDetected = _gaps.Count > 0 && (outOfOrder || _gaps.Count > gapsBefore);
        return new TcpReassemblyResult(
            newData,
            outOfOrder,
            retransmission,
            gapDetected,
            gapDetected ? _gaps[0].Start : null,
            gapDetected ? _gaps[0].End : null);
    }

    /// <summary>从指定扩展序号读取连续字节（超出保留窗口时截断）。</summary>
    public ReadOnlyMemory<byte> ReadContiguous(long fromSeq, int maxBytes)
    {
        if (maxBytes <= 0 || _bufferCount == 0)
        {
            return ReadOnlyMemory<byte>.Empty;
        }

        var offset = Math.Max(0, fromSeq - _bufferStartSeq);
        if (offset >= _bufferCount)
        {
            return ReadOnlyMemory<byte>.Empty;
        }

        var available = _bufferCount - (int)offset;
        return _buffer.AsMemory((int)offset, Math.Min(maxBytes, available));
    }

    /// <summary>裁剪保留窗口：丢弃 <paramref name="beforeSeq"/> 之前的数据，但至少保留尾部 <paramref name="keepTail"/> 字节。</summary>
    public void Prune(long beforeSeq, int keepTail)
    {
        var cutoff = Math.Min(beforeSeq, _nextExpected - Math.Max(0, keepTail));
        var drop = cutoff - _bufferStartSeq;
        if (drop <= 0)
        {
            return;
        }

        if (drop >= _bufferCount)
        {
            _bufferCount = 0;
            _bufferStartSeq = _nextExpected;
            return;
        }

        var remaining = _bufferCount - (int)drop;
        Buffer.BlockCopy(_buffer, (int)drop, _buffer, 0, remaining);
        _bufferCount = remaining;
        _bufferStartSeq += drop;
    }

    private void Start(TcpSegment segment)
    {
        var dataSeq = segment.Sequence + (segment.IsSyn ? 1u : 0u);
        _nextExpected = dataSeq;
        _bufferStartSeq = dataSeq;
        _started = true;
    }

    private long Extend(uint sequence)
    {
        var delta = unchecked((int)(sequence - (uint)_nextExpected));
        return _nextExpected + delta;
    }

    private void AcceptContiguous(long start, ReadOnlyMemory<byte> payload, List<ReadOnlyMemory<byte>> newData)
    {
        var skip = start < _nextExpected ? (int)(_nextExpected - start) : 0;
        if (skip >= payload.Length)
        {
            return;
        }

        var slice = payload[skip..];
        Append(slice.Span);
        _nextExpected += slice.Length;
        newData.Add(slice);
    }

    private void DrainPending(List<ReadOnlyMemory<byte>> newData)
    {
        while (_pending.Count > 0 && _pending[0].Start <= _nextExpected)
        {
            var head = _pending[0];
            _pending.RemoveAt(0);
            AcceptContiguous(head.Start, head.Data, newData);
        }
    }

    private void InsertPending(long start, ReadOnlyMemory<byte> payload)
    {
        if (_pending.Count >= MaxPendingSegments)
        {
            return;
        }

        var index = _pending.Count;
        while (index > 0 && _pending[index - 1].Start > start)
        {
            index--;
        }

        _pending.Insert(index, new PendingSegment(start, payload.ToArray()));
    }

    private void RebuildGaps()
    {
        _gaps.Clear();
        var cursor = _nextExpected;
        foreach (var segment in _pending)
        {
            var end = segment.Start + segment.Data.Length;
            if (segment.Start > cursor)
            {
                _gaps.Add(new StreamGap(cursor, segment.Start));
            }

            if (end > cursor)
            {
                cursor = end;
            }
        }
    }

    private void Append(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return;
        }

        EnsureCapacity(_bufferCount + data.Length);
        data.CopyTo(_buffer.AsSpan(_bufferCount));
        _bufferCount += data.Length;
        TrimBuffered();
    }

    private void EnsureCapacity(int required)
    {
        if (required <= _buffer.Length)
        {
            return;
        }

        var capacity = _buffer.Length;
        while (capacity < required)
        {
            capacity = capacity > int.MaxValue / 2 ? required : capacity * 2;
        }

        Array.Resize(ref _buffer, capacity);
    }

    private void TrimBuffered()
    {
        if (_bufferCount <= _maxBufferedBytes)
        {
            return;
        }

        var drop = _bufferCount - _keepTail;
        if (drop <= 0)
        {
            return;
        }

        Buffer.BlockCopy(_buffer, drop, _buffer, 0, _bufferCount - drop);
        _bufferCount -= drop;
        _bufferStartSeq += drop;
    }

    private readonly record struct PendingSegment(long Start, ReadOnlyMemory<byte> Data);
}
