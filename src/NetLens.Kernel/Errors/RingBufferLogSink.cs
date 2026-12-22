namespace NetLens.Kernel.Errors;

using NetLens.Kernel.Contracts;

/// <summary>内存环形缓冲日志落点（诊断面板/诊断包/测试使用）。</summary>
public sealed class RingBufferLogSink : ILogSink
{
    private readonly object _gate = new();
    private readonly LogEntry?[] _entries;
    private int _next;
    private int _count;

    /// <summary>构造环形缓冲。</summary>
    public RingBufferLogSink(int capacity = 4096, LogLevel minLevel = LogLevel.Info)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _entries = new LogEntry?[capacity];
        MinLevel = minLevel;
    }

    /// <inheritdoc />
    public LogLevel MinLevel { get; }

    /// <summary>日志写入后触发（参数为已入环条目；订阅者异常不得影响日志写入，由订阅封装自行处理）。</summary>
    public event Action<LogEntry>? EntryWritten;

    /// <summary>当前缓存条数。</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _count;
            }
        }
    }

    /// <inheritdoc />
    public void Write(in LogEntry entry)
    {
        if (entry.Level < MinLevel)
        {
            return;
        }

        lock (_gate)
        {
            _entries[_next] = entry;
            _next = (_next + 1) % _entries.Length;
            if (_count < _entries.Length)
            {
                _count++;
            }
        }

        EntryWritten?.Invoke(entry);
    }

    /// <inheritdoc />
    public void Flush()
    {
    }

    /// <summary>按时间顺序取快照。</summary>
    public IReadOnlyList<LogEntry> Snapshot(Func<LogEntry, bool>? filter = null, int max = 500)
    {
        LogEntry[] ordered;
        lock (_gate)
        {
            ordered = new LogEntry[_count];
            var start = _count == _entries.Length ? _next : 0;
            for (var i = 0; i < _count; i++)
            {
                ordered[i] = _entries[(start + i) % _entries.Length]!;
            }
        }

        var result = new List<LogEntry>();
        for (var i = ordered.Length - 1; i >= 0 && result.Count < max; i--)
        {
            if (filter is null || filter(ordered[i]))
            {
                result.Add(ordered[i]);
            }
        }

        result.Reverse();
        return result;
    }
}
