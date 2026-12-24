namespace NetLens.Services.WeChat;

using NetLens.Kernel.WeChat;

/// <summary>
/// 包内文件读取缓存（F332 的最小实现）：以「包 Id + 相对路径 + 内容哈希 + 读取上限」为键，
/// 按字节配额做 LRU 淘汰；单项超过配额不缓存，避免大文件把缓存冲空。
/// </summary>
public sealed class MiniProgramContentCache
{
    /// <summary>默认配额（32 MB）。</summary>
    public const long DefaultQuotaBytes = 32L * 1024 * 1024;

    private readonly long _quota;
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _index = new(StringComparer.Ordinal);
    private readonly LinkedList<CacheEntry> _order = new();
    private readonly object _sync = new();
    private long _bytes;
    private long _hits;
    private long _misses;

    /// <summary>构造缓存。</summary>
    /// <param name="quotaBytes">字节配额（≤0 用默认 32 MB）。</param>
    public MiniProgramContentCache(long quotaBytes = DefaultQuotaBytes) =>
        _quota = quotaBytes > 0 ? quotaBytes : DefaultQuotaBytes;

    /// <summary>当前占用字节数。</summary>
    public long Bytes
    {
        get { lock (_sync) { return _bytes; } }
    }

    /// <summary>当前条目数。</summary>
    public int Count
    {
        get { lock (_sync) { return _index.Count; } }
    }

    /// <summary>命中次数。</summary>
    public long Hits
    {
        get { lock (_sync) { return _hits; } }
    }

    /// <summary>未命中次数。</summary>
    public long Misses
    {
        get { lock (_sync) { return _misses; } }
    }

    /// <summary>取缓存（命中时刷新 LRU 位置）。</summary>
    /// <param name="key">缓存键。</param>
    /// <param name="content">命中内容。</param>
    public bool TryGet(string key, out MiniProgramFileContent? content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        lock (_sync)
        {
            if (!_index.TryGetValue(key, out var node))
            {
                _misses++;
                content = null;
                return false;
            }

            _hits++;
            _order.Remove(node);
            _order.AddFirst(node);
            content = node.Value.Content;
            return true;
        }
    }

    /// <summary>写入缓存（按字节配额淘汰最久未用项；单项超配额直接跳过）。</summary>
    /// <param name="key">缓存键。</param>
    /// <param name="content">内容。</param>
    /// <param name="bytes">占用的字节数（通常为实际读取字节数）。</param>
    public void Set(string key, MiniProgramFileContent content, long bytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(content);
        var weight = Math.Max(1, bytes);
        if (weight > _quota)
        {
            return;
        }

        lock (_sync)
        {
            if (_index.TryGetValue(key, out var existing))
            {
                _order.Remove(existing);
                _bytes -= existing.Value.Bytes;
                _index.Remove(key);
            }

            while (_bytes + weight > _quota && _order.Last is { } last)
            {
                _order.RemoveLast();
                _index.Remove(last.Value.Key);
                _bytes -= last.Value.Bytes;
            }

            var node = _order.AddFirst(new CacheEntry(key, content, weight));
            _index[key] = node;
            _bytes += weight;
        }
    }

    /// <summary>清空缓存（删除包或产物变化时调用）。</summary>
    public void Clear()
    {
        lock (_sync)
        {
            _index.Clear();
            _order.Clear();
            _bytes = 0;
        }
    }

    private sealed record CacheEntry(string Key, MiniProgramFileContent Content, long Bytes);
}
