namespace NetLens.Modules.Knowledge;

using System.Text.RegularExpressions;
using NetLens.Kernel.Contracts;

/// <summary>知识缺口记录（§14.4）：问题归一化后本地计数，最多保留 200 条（无持久化）。</summary>
public sealed partial class KnowledgeGapRecorder
{
    private readonly object _sync = new();
    private readonly Dictionary<string, GapState> _gaps = new(StringComparer.Ordinal);
    private readonly int _maxEntries;
    private readonly IClock _clock;

    /// <summary>创建缺口记录器。</summary>
    /// <param name="maxEntries">最大条目数（缺省 200）。</param>
    /// <param name="clock">时钟（可选）。</param>
    public KnowledgeGapRecorder(int maxEntries = 200, IClock? clock = null)
    {
        _maxEntries = Math.Max(1, maxEntries);
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>当前记录条目数。</summary>
    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _gaps.Count;
            }
        }
    }

    /// <summary>记录一次未命中问题（空问题忽略；超出上限的新问题忽略）。</summary>
    public void Record(string? question)
    {
        var normalized = Normalize(question);
        if (normalized.Length == 0)
        {
            return;
        }

        var now = _clock.UtcNow;
        lock (_sync)
        {
            if (_gaps.TryGetValue(normalized, out var state))
            {
                _gaps[normalized] = new GapState(state.Count + 1, now);
            }
            else if (_gaps.Count < _maxEntries)
            {
                _gaps[normalized] = new GapState(1, now);
            }
        }
    }

    /// <summary>缺口快照（次数降序、问题升序）。</summary>
    public IReadOnlyList<KnowledgeGapSummary> Snapshot()
    {
        lock (_sync)
        {
            return [.. _gaps
                .Select(pair => new KnowledgeGapSummary(pair.Key, pair.Value.Count, pair.Value.LastAt))
                .OrderByDescending(gap => gap.Count)
                .ThenBy(gap => gap.NormalizedQuestion, StringComparer.Ordinal)];
        }
    }

    /// <summary>归一化问题：去首尾空白、折叠连续空白、转小写。</summary>
    public static string Normalize(string? question) =>
        string.IsNullOrWhiteSpace(question) ? string.Empty : Whitespace().Replace(question.Trim(), " ").ToLowerInvariant();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    private readonly record struct GapState(int Count, DateTimeOffset LastAt);
}
