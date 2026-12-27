namespace NetLens.Kernel.Errors;

/// <summary>
/// 日志采样器（§11.2）：按 Category 做固定秒窗口限流 + 每类首 N 条无条件放行。
/// Warn 及以上级别永不采样（避免丢失可恢复/错误事件）；时钟可注入便于测试。
/// </summary>
public sealed class LogSampler
{
    private const int MaxTrackedCategories = 4096;

    private readonly int _maxPerCategoryPerSecond;
    private readonly int _alwaysLogFirst;
    private readonly Func<long> _clockMs;
    private readonly object _gate = new();
    private readonly Dictionary<string, Bucket> _buckets = new(StringComparer.Ordinal);
    private long _suppressed;

    /// <summary>构造采样器。</summary>
    /// <param name="maxPerCategoryPerSecond">每 Category 每秒最多通过条数（不含首 N 条直通）。</param>
    /// <param name="alwaysLogFirst">每个 Category 累计前 N 条无条件通过。</param>
    /// <param name="clockMs">毫秒时钟（缺省 <see cref="Environment.TickCount64"/>，测试可注入）。</param>
    public LogSampler(int maxPerCategoryPerSecond = 200, int alwaysLogFirst = 20, Func<long>? clockMs = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPerCategoryPerSecond, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(alwaysLogFirst);
        _maxPerCategoryPerSecond = maxPerCategoryPerSecond;
        _alwaysLogFirst = alwaysLogFirst;
        _clockMs = clockMs ?? (static () => Environment.TickCount64);
    }

    /// <summary>被采样抑制的条数。</summary>
    public long SuppressedCount => Interlocked.Read(ref _suppressed);

    /// <summary>当前跟踪的 Category 数量。</summary>
    public int TrackedCategoryCount
    {
        get
        {
            lock (_gate)
            {
                return _buckets.Count;
            }
        }
    }

    /// <summary>判断一条日志是否应写入。</summary>
    /// <param name="entry">日志条目。</param>
    public bool ShouldWrite(in LogEntry entry)
    {
        if (entry.Level >= LogLevel.Warn)
        {
            return true;
        }

        var category = entry.Category ?? string.Empty;
        var second = _clockMs() / 1000;
        lock (_gate)
        {
            if (_buckets.Count >= MaxTrackedCategories && !_buckets.ContainsKey(category))
            {
                PruneExpired(second);
            }

            if (!_buckets.TryGetValue(category, out var bucket))
            {
                bucket = new Bucket { Second = second };
                _buckets[category] = bucket;
            }

            bucket.Total++;
            if (bucket.Total <= _alwaysLogFirst)
            {
                return true;
            }

            if (bucket.Second != second)
            {
                bucket.Second = second;
                bucket.InWindow = 0;
            }

            if (bucket.InWindow >= _maxPerCategoryPerSecond)
            {
                Interlocked.Increment(ref _suppressed);
                return false;
            }

            bucket.InWindow++;
            return true;
        }
    }

    private void PruneExpired(long currentSecond)
    {
        List<string>? expired = null;
        foreach (var pair in _buckets)
        {
            if (pair.Value.Second != currentSecond)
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
            _buckets.Remove(key);
        }
    }

    private sealed class Bucket
    {
        public long Second { get; set; }

        public int InWindow { get; set; }

        public int Total { get; set; }
    }
}
