namespace NetLens.Kernel.Errors;

/// <summary>
/// 相同异常指纹聚合器（§11.2）：同一指纹在时间窗口内只放行首条，后续抑制并累计次数；
/// 窗口过期或超出最大指纹数（淘汰最旧）后重新放行。无异常的条目原样直通。
/// </summary>
public sealed class ErrorAggregator
{
    private readonly TimeSpan _window;
    private readonly int _maxDistinct;
    private readonly Func<DateTimeOffset> _nowUtc;
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>构造聚合器。</summary>
    /// <param name="windowSeconds">聚合窗口（秒）。</param>
    /// <param name="maxDistinct">最大指纹数（超出淘汰最旧）。</param>
    /// <param name="nowUtc">当前 UTC 时间（缺省 <see cref="DateTimeOffset.UtcNow"/>，测试可注入）。</param>
    public ErrorAggregator(int windowSeconds = 10, int maxDistinct = 256, Func<DateTimeOffset>? nowUtc = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(windowSeconds, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDistinct, 1);
        _window = TimeSpan.FromSeconds(windowSeconds);
        _maxDistinct = maxDistinct;
        _nowUtc = nowUtc ?? (static () => DateTimeOffset.UtcNow);
    }

    /// <summary>当前跟踪的指纹数量。</summary>
    public int TrackedCount
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>跟踪一条日志：首条返回原条目；窗口内重复返回 <c>null</c> 并给出累计抑制次数。</summary>
    /// <param name="entry">日志条目。</param>
    /// <param name="suppressed">本次被抑制时，该指纹在窗口内的累计抑制次数（首条 / 直通为 0）。</param>
    public LogEntry? Track(in LogEntry entry, out int suppressed)
    {
        suppressed = 0;
        if (entry.Exception is null)
        {
            return entry;
        }

        var now = _nowUtc();
        var key = BuildFingerprint(entry);
        lock (_gate)
        {
            PruneExpired(now);
            if (_entries.TryGetValue(key, out var existing))
            {
                existing.Suppressed++;
                suppressed = existing.Suppressed;
                return null;
            }

            if (_entries.Count >= _maxDistinct)
            {
                EvictOldest();
            }

            _entries[key] = new Entry { FirstSeen = now };
            return entry;
        }
    }

    private static string BuildFingerprint(in LogEntry entry)
    {
        var exception = entry.Exception!;
        return $"{entry.EventId}|{entry.Category}|{exception.GetType().FullName}|{exception.Message}";
    }

    private void PruneExpired(DateTimeOffset now)
    {
        List<string>? expired = null;
        foreach (var pair in _entries)
        {
            if (now - pair.Value.FirstSeen >= _window)
            {
                (expired ??= []).Add(pair.Key);
            }
        }

        if (expired is null)
        {
            return;
        }

        foreach (var key in expired)
        {
            _entries.Remove(key);
        }
    }

    private void EvictOldest()
    {
        string? oldestKey = null;
        var oldest = DateTimeOffset.MaxValue;
        foreach (var pair in _entries)
        {
            if (pair.Value.FirstSeen < oldest)
            {
                oldest = pair.Value.FirstSeen;
                oldestKey = pair.Key;
            }
        }

        if (oldestKey is not null)
        {
            _entries.Remove(oldestKey);
        }
    }

    private sealed class Entry
    {
        public DateTimeOffset FirstSeen { get; init; }

        public int Suppressed { get; set; }
    }
}
