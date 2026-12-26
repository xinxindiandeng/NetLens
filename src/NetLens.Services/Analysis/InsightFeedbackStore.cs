namespace NetLens.Services.Analysis;

using NetLens.Kernel.Models;

/// <summary>
/// 分析洞察反馈存储（§12）：内存级记录用户对洞察的反馈（采纳 / 拒绝 / 忽略 / 误报 / 有用）。
/// 当前按进程生命周期保存；不训练模型，只供排序先验与诊断查看。
/// </summary>
public sealed class InsightFeedbackStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, List<(long? SessionId, AnalysisFeedback Feedback)>> _items = new(StringComparer.Ordinal);

    /// <summary>已记录反馈的洞察条数。</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _items.Count;
            }
        }
    }

    /// <summary>记录一条反馈。</summary>
    /// <param name="insightId">洞察 Id。</param>
    /// <param name="sessionId">会话 Id（可空）。</param>
    /// <param name="feedback">反馈类型。</param>
    /// <param name="ct">取消令牌。</param>
    public Task RecordAsync(string insightId, long? sessionId, AnalysisFeedback feedback, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_items.TryGetValue(insightId, out var list))
            {
                list = [];
                _items[insightId] = list;
            }

            list.Add((sessionId, feedback));
        }

        return Task.CompletedTask;
    }

    /// <summary>取某洞察最近一次反馈；无记录返回 <c>null</c>。</summary>
    /// <param name="insightId">洞察 Id。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AnalysisFeedback?> GetAsync(string insightId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(_items.TryGetValue(insightId, out var list) && list.Count > 0
                ? list[^1].Feedback
                : (AnalysisFeedback?)null);
        }
    }

    /// <summary>列出某洞察的全部反馈（按记录顺序）。</summary>
    /// <param name="insightId">洞察 Id。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<IReadOnlyList<AnalysisFeedback>> ListAsync(string insightId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            IReadOnlyList<AnalysisFeedback> result = _items.TryGetValue(insightId, out var list)
                ? list.Select(item => item.Feedback).ToList()
                : [];
            return Task.FromResult(result);
        }
    }
}
