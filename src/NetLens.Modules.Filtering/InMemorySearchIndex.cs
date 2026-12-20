namespace NetLens.Modules.Filtering;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 内存搜索索引：单会话文本倒排（词元 ≥ <c>MinTokenLen</c>）+ 子串/整词回退扫描，按写入顺序返回候选包 ID。
/// 超过 <c>MaxEntries</c> 时按 FIFO 淘汰最旧条目。
/// </summary>
public sealed class InMemorySearchIndex : ISearchIndex
{
    private readonly object _gate = new();
    private readonly Dictionary<long, Entry> _entries = new();
    private readonly Dictionary<string, HashSet<long>> _inverted = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<long> _order = new();
    private readonly HashSet<long> _coveredSessions = [];
    private readonly int _maxEntries;
    private readonly bool _enableInverted;
    private readonly int _minTokenLen;
    private long _nextOrder;

    /// <summary>构造内存搜索索引。</summary>
    /// <param name="maxEntries">最大索引条目数（默认 500000），超出后 FIFO 淘汰。</param>
    /// <param name="enableInverted">是否启用倒排加速（默认启用）。</param>
    /// <param name="minTokenLen">倒排词元最小长度（默认 2）。</param>
    public InMemorySearchIndex(int maxEntries = 500000, bool enableInverted = true, int minTokenLen = 2)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntries);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minTokenLen);

        _maxEntries = maxEntries;
        _enableInverted = enableInverted;
        _minTokenLen = minTokenLen;
    }

    /// <summary>当前索引条目数。</summary>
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

    /// <inheritdoc />
    public void Index(PacketIndexEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            if (_entries.ContainsKey(entry.PacketId))
            {
                RemoveCore(entry.PacketId);
            }

            while (_entries.Count >= _maxEntries && _order.Count > 0)
            {
                var oldest = _order.Dequeue();
                if (_entries.ContainsKey(oldest))
                {
                    RemoveCore(oldest);
                }
            }

            _entries[entry.PacketId] = new Entry(entry.PacketId, entry.SessionId, entry.Text ?? string.Empty, _nextOrder++);
            _order.Enqueue(entry.PacketId);
            if (_enableInverted)
            {
                IndexTokens(entry.PacketId, entry.Text);
            }
        }
    }

    /// <inheritdoc />
    public bool Remove(long packetId)
    {
        lock (_gate)
        {
            return RemoveCore(packetId);
        }
    }

    /// <inheritdoc />
    public IAsyncEnumerable<long> QueryAsync(SearchQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return YieldAsync(QueryCore(query), ct);
    }

    /// <inheritdoc />
    public Task<int> CountAsync(SearchQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(QueryCore(query with { MaxResults = int.MaxValue }).Count);
    }

    /// <inheritdoc />
    public bool CoversSession(long sessionId)
    {
        lock (_gate)
        {
            return _coveredSessions.Contains(sessionId);
        }
    }

    /// <inheritdoc />
    public void MarkSessionCovered(long sessionId)
    {
        lock (_gate)
        {
            _coveredSessions.Add(sessionId);
        }
    }

    private static async IAsyncEnumerable<long> YieldAsync(IReadOnlyList<long> ids, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            yield return id;
        }
    }

    private static bool Matches(string text, string query, SearchMode mode, bool caseSensitive)
    {
        if (query.Length == 0 || text.Length < query.Length)
        {
            return false;
        }

        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (mode == SearchMode.Substring)
        {
            return text.Contains(query, comparison);
        }

        var start = 0;
        while (start <= text.Length - query.Length)
        {
            var found = text.IndexOf(query, start, comparison);
            if (found < 0)
            {
                return false;
            }

            var beforeOk = found == 0 || !IsWordChar(text[found - 1]);
            var after = found + query.Length;
            var afterOk = after >= text.Length || !IsWordChar(text[after]);
            if (beforeOk && afterOk)
            {
                return true;
            }

            start = found + 1;
        }

        return false;
    }

    private static bool IsWordChar(char value) => char.IsLetterOrDigit(value) || value == '_';

    private static bool IsTokenChar(char value) => char.IsLetterOrDigit(value);

    private List<long> QueryCore(SearchQuery query)
    {
        var results = new List<long>();
        if (string.IsNullOrEmpty(query.Text) || query.MaxResults <= 0 || query.Mode is not (SearchMode.Substring or SearchMode.WholeWord))
        {
            return results;
        }

        lock (_gate)
        {
            var candidates = GatherCandidates(query.Text);
            candidates.Sort(static (left, right) => left.Order.CompareTo(right.Order));
            foreach (var entry in candidates)
            {
                if (entry.SessionId != query.SessionId || !Matches(entry.Text, query.Text, query.Mode, query.CaseSensitive))
                {
                    continue;
                }

                results.Add(entry.PacketId);
                if (results.Count >= query.MaxResults)
                {
                    break;
                }
            }
        }

        return results;
    }

    private List<Entry> GatherCandidates(string text)
    {
        if (_enableInverted && IsSingleToken(text) && text.Length >= _minTokenLen && _inverted.TryGetValue(text, out var ids))
        {
            var hit = new List<Entry>(ids.Count);
            foreach (var id in ids)
            {
                if (_entries.TryGetValue(id, out var entry))
                {
                    hit.Add(entry);
                }
            }

            return hit;
        }

        var all = new List<Entry>(_entries.Count);
        foreach (var entry in _entries.Values)
        {
            all.Add(entry);
        }

        return all;
    }

    private static bool IsSingleToken(string text)
    {
        foreach (var ch in text)
        {
            if (!IsTokenChar(ch))
            {
                return false;
            }
        }

        return text.Length > 0;
    }

    private bool RemoveCore(long packetId)
    {
        if (!_entries.Remove(packetId, out var entry))
        {
            return false;
        }

        if (_enableInverted)
        {
            RemoveTokens(packetId, entry.Text);
        }

        return true;
    }

    private void IndexTokens(long packetId, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var isToken = i < text.Length && IsTokenChar(text[i]);
            if (isToken && start < 0)
            {
                start = i;
            }
            else if (!isToken && start >= 0)
            {
                AddToken(packetId, text.AsSpan(start, i - start));
                start = -1;
            }
        }
    }

    private void AddToken(long packetId, ReadOnlySpan<char> token)
    {
        if (token.Length < _minTokenLen)
        {
            return;
        }

        var key = token.ToString();
        if (!_inverted.TryGetValue(key, out var ids))
        {
            ids = [];
            _inverted[key] = ids;
        }

        ids.Add(packetId);
    }

    private void RemoveTokens(long packetId, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var isToken = i < text.Length && IsTokenChar(text[i]);
            if (isToken && start < 0)
            {
                start = i;
            }
            else if (!isToken && start >= 0)
            {
                if (i - start >= _minTokenLen && _inverted.TryGetValue(text.Substring(start, i - start), out var ids))
                {
                    ids.Remove(packetId);
                    if (ids.Count == 0)
                    {
                        _inverted.Remove(text.Substring(start, i - start));
                    }
                }

                start = -1;
            }
        }
    }

    private sealed record Entry(long PacketId, long SessionId, string Text, long Order);
}
