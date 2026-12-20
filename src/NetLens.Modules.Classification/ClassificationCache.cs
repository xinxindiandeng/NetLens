namespace NetLens.Modules.Classification;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>分类结果缓存（特征哈希 → 结果，容量 + TTL；线程安全）。</summary>
public sealed class ClassificationCache
{
    private readonly object _gate = new();
    private readonly Dictionary<ulong, Entry> _entries = [];
    private readonly int _capacity;
    private readonly TimeSpan _ttl;
    private readonly IClock _clock;

    /// <summary>构造缓存。</summary>
    public ClassificationCache(int capacity = 100000, TimeSpan? ttl = null, IClock? clock = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _capacity = capacity;
        _ttl = ttl ?? TimeSpan.FromMinutes(10);
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>当前缓存条目数。</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>尝试取未过期的缓存结果。</summary>
    public bool TryGet(ulong key, out ClassificationResult result)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var entry))
            {
                if (_clock.UtcNow - entry.CreatedAt <= _ttl)
                {
                    result = entry.Result;
                    return true;
                }

                _entries.Remove(key);
            }

            result = null!;
            return false;
        }
    }

    /// <summary>写入缓存；容量满时先清过期条目，仍满则淘汰最旧条目。</summary>
    public void Set(ulong key, ClassificationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        lock (_gate)
        {
            if (!_entries.ContainsKey(key) && _entries.Count >= _capacity)
            {
                EvictOne();
            }

            _entries[key] = new Entry(result, _clock.UtcNow);
        }
    }

    /// <summary>清空缓存。</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
        }
    }

    private void EvictOne()
    {
        var now = _clock.UtcNow;
        ulong? expiredKey = null;
        ulong? oldestKey = null;
        var oldestAt = DateTimeOffset.MaxValue;
        foreach (var pair in _entries)
        {
            if (now - pair.Value.CreatedAt > _ttl)
            {
                expiredKey = pair.Key;
                break;
            }

            if (pair.Value.CreatedAt < oldestAt)
            {
                oldestAt = pair.Value.CreatedAt;
                oldestKey = pair.Key;
            }
        }

        var victim = expiredKey ?? oldestKey;
        if (victim is not null)
        {
            _entries.Remove(victim.Value);
        }
    }

    private readonly record struct Entry(ClassificationResult Result, DateTimeOffset CreatedAt);
}
