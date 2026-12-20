namespace NetLens.Services.Search;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Dissection;

/// <summary>
/// 搜索服务（M07 搜索编排）：按请求在会话包负载/整包字节/协议字段中查找命中并生成片段。
/// 可注入 <see cref="ISearchIndex"/>（内存倒排或 SQLite FTS5）加速子串/整词候选筛选：
/// 索引覆盖会话时直接查索引；未覆盖时全量扫描并顺带补建索引；索引异常降级全量扫描并记 <c>FLT-2001</c>。
/// </summary>
public sealed class SearchService
{
    private const int ProgressBatch = 128;
    private const int MinIndexedQueryLength = 3;
    private const string LogCategory = "NetLens.Services.Search";

    private readonly ISessionStore _store;
    private readonly DissectorPipeline? _pipeline;
    private readonly ISearchIndex? _index;
    private readonly ILogSink _log;
    private readonly IClock _clock;

    /// <summary>构造搜索服务。</summary>
    /// <param name="store">会话存储。</param>
    /// <param name="pipeline">解析管线（负载/字段搜索与预过滤需要；仅整包字节搜索可缺省）。</param>
    /// <param name="index">可选搜索索引（缺省时始终全量扫描）。</param>
    /// <param name="log">日志接收器。</param>
    /// <param name="clock">时钟。</param>
    public SearchService(
        ISessionStore store,
        DissectorPipeline? pipeline = null,
        ISearchIndex? index = null,
        ILogSink? log = null,
        IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _pipeline = pipeline;
        _index = index;
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>按请求搜索并流式返回命中（最多 <see cref="SearchRequest.MaxResults"/> 条；取消时记 <c>FLT-2002</c> 并抛出）。</summary>
    public async IAsyncEnumerable<SearchHit> SearchAsync(SearchRequest request, IProgress<int>? progress, [EnumeratorCancellation] CancellationToken ct)
    {
        var compiled = CompiledSearch.Create(request, _pipeline is not null);
        var limit = request.MaxResults;
        var emitted = 0;
        long scanned = 0;
        var completed = false;
        var indexUsable = _index is not null && IsIndexable(compiled);
        try
        {
            if (indexUsable && await TryQueryIndexAsync(compiled, ct).ConfigureAwait(false) is { } indexedHits)
            {
                progress?.Report(100);
                foreach (var hit in indexedHits)
                {
                    ct.ThrowIfCancellationRequested();
                    if (emitted >= limit)
                    {
                        completed = true;
                        yield break;
                    }

                    emitted++;
                    yield return hit;
                }

                completed = true;
                yield break;
            }

            var buildIndex = indexUsable && !IsCovered(request.SessionId);
            var total = Math.Max(1, await _store.CountPacketsAsync(request.SessionId, ct).ConfigureAwait(false));
            long? after = null;
            var hits = new List<SearchHit>(2);
            while (emitted < limit)
            {
                var pageCount = 0;
                await foreach (var record in _store.QueryPacketsAsync(new PacketQuery(request.SessionId, after, PacketQuery.MaxLimit), ct).ConfigureAwait(false))
                {
                    ct.ThrowIfCancellationRequested();
                    pageCount++;
                    scanned++;
                    after = record.Sequence;
                    var dissection = Dissect(record);
                    if (buildIndex)
                    {
                        buildIndex = TryIndexRecord(record, dissection);
                    }

                    hits.Clear();
                    Evaluate(compiled, record, dissection, hits);
                    foreach (var hit in hits)
                    {
                        if (emitted >= limit)
                        {
                            break;
                        }

                        emitted++;
                        yield return hit;
                    }

                    if (emitted >= limit)
                    {
                        break;
                    }

                    if (scanned % ProgressBatch == 0)
                    {
                        progress?.Report((int)Math.Min(99, scanned * 100 / total));
                    }
                }

                if (emitted >= limit || pageCount < PacketQuery.MaxLimit)
                {
                    break;
                }
            }

            if (buildIndex)
            {
                MarkCovered(request.SessionId);
            }

            progress?.Report(100);
            completed = true;
        }
        finally
        {
            if (!completed && ct.IsCancellationRequested)
            {
                _log.Write(new LogEntry(
                    _clock.UtcNow,
                    LogLevel.Info,
                    LogCategory,
                    LogEvents.SearchCancelled,
                    $"搜索已取消：会话 {request.SessionId}，已扫描 {scanned} 包。",
                    SessionId: request.SessionId));
            }
        }
    }

    /// <summary>查找包 ID 大于 <paramref name="afterPacketId"/> 的下一条命中（用于「下一条」跳转）；没有返回 <c>null</c>。</summary>
    public async Task<SearchHit?> FindNextAsync(SearchRequest request, long afterPacketId, CancellationToken ct)
    {
        await foreach (var hit in SearchAsync(request, null, ct).ConfigureAwait(false))
        {
            if (hit.PacketId > afterPacketId)
            {
                return hit;
            }
        }

        return null;
    }

    /// <summary>统计命中数（受 <see cref="SearchRequest.MaxResults"/> 上限约束）。</summary>
    public async Task<int> CountAsync(SearchRequest request, CancellationToken ct)
    {
        var count = 0;
        await foreach (var hit in SearchAsync(request, null, ct).ConfigureAwait(false))
        {
            _ = hit;
            count++;
        }

        return count;
    }

    private static bool IsIndexable(CompiledSearch compiled) =>
        compiled.Mode is SearchMode.Substring or SearchMode.WholeWord
        && compiled.Request.Scope == SearchScope.Payload
        && compiled.Text.Length >= MinIndexedQueryLength;

    private static void Evaluate(CompiledSearch compiled, PacketRecord record, DissectedPacket? dissection, List<SearchHit> hits)
    {
        var request = compiled.Request;
        if (!SearchMatcher.MatchesProtocols(record, dissection, request.Protocols))
        {
            return;
        }

        if (request.PreFilter is not null)
        {
            var context = new FilterEvalContext(record, dissection, null);
            if (!request.PreFilter.Matches(in context))
            {
                return;
            }
        }

        if (record.Buffer is null)
        {
            return;
        }

        if (compiled.Mode == SearchMode.ExactField)
        {
            if (dissection is not null)
            {
                SearchMatcher.MatchFields(compiled, record, dissection, hits);
            }

            return;
        }

        var frame = record.Buffer.Memory;
        var payload = ReadOnlyMemory<byte>.Empty;
        var payloadOffset = 0;
        var hasPayload = dissection is not null && SearchMatcher.TryGetPayload(record, dissection, out payload, out payloadOffset);
        if (request.Scope == SearchScope.Payload)
        {
            if (hasPayload && SearchMatcher.TryFind(compiled, payload.Span, out var payloadMatch))
            {
                hits.Add(CreateHit(compiled, record, payload.Span, payloadOffset, payloadMatch, SearchHitLocation.Payload));
            }

            return;
        }

        if (!SearchMatcher.TryFind(compiled, frame.Span, out var packetMatch))
        {
            return;
        }

        var absolute = packetMatch.Offset;
        var inPayload = request.Scope == SearchScope.All && hasPayload
            && absolute >= payloadOffset && absolute < payloadOffset + payload.Length;
        var location = inPayload ? SearchHitLocation.Payload : SearchHitLocation.PacketBytes;
        hits.Add(CreateHit(compiled, record, frame.Span, 0, packetMatch, location));
    }

    private static SearchHit CreateHit(CompiledSearch compiled, PacketRecord record, ReadOnlySpan<byte> data, int baseOffset, BufferMatch match, SearchHitLocation location)
    {
        var snippet = SearchMatcher.BuildSnippet(data, match, compiled.Request.ContextBytes, out var relativeSpans);
        return new SearchHit(
            record.Id,
            record.Sequence,
            record.FlowId,
            location,
            baseOffset + match.Offset,
            match.Length,
            snippet,
            relativeSpans);
    }

    private async Task<List<SearchHit>?> TryQueryIndexAsync(CompiledSearch compiled, CancellationToken ct)
    {
        var request = compiled.Request;
        if (!IsCovered(request.SessionId))
        {
            return null;
        }

        try
        {
            var query = new SearchQuery(request.SessionId, compiled.Text, request.Mode, request.CaseSensitive, request.MaxResults);
            var ids = new List<long>();
            await foreach (var id in _index!.QueryAsync(query, ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                ids.Add(id);
            }

            var records = new List<PacketRecord>(ids.Count);
            foreach (var id in ids)
            {
                var record = await _store.GetPacketAsync(id, ct).ConfigureAwait(false);
                if (record is not null)
                {
                    records.Add(record);
                }
            }

            records.Sort(static (left, right) => left.Sequence.CompareTo(right.Sequence));
            var hits = new List<SearchHit>();
            foreach (var record in records)
            {
                ct.ThrowIfCancellationRequested();
                Evaluate(compiled, record, Dissect(record), hits);
                if (hits.Count >= request.MaxResults)
                {
                    break;
                }
            }

            if (hits.Count > request.MaxResults)
            {
                hits.RemoveRange(request.MaxResults, hits.Count - request.MaxResults);
            }

            return hits;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            LogDegraded(ex);
            return null;
        }
    }

    private bool IsCovered(long sessionId)
    {
        if (_index is null)
        {
            return false;
        }

        try
        {
            return _index.CoversSession(sessionId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            LogDegraded(ex);
            return false;
        }
    }

    private bool TryIndexRecord(PacketRecord record, DissectedPacket? dissection)
    {
        if (_index is null || dissection is null || record.Buffer is null)
        {
            return true;
        }

        try
        {
            if (!SearchMatcher.TryGetPayload(record, dissection, out var payload, out _))
            {
                return true;
            }

            var text = SearchMatcher.DecodeIndexText(payload.Span);
            if (text.Length > 0)
            {
                _index.Index(new PacketIndexEntry(
                    record.SessionId,
                    record.Id,
                    record.FlowId,
                    SearchMatcher.ProtocolFilterName(record.AppProtocol),
                    text));
            }

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            LogDegraded(ex);
            return false;
        }
    }

    private void MarkCovered(long sessionId)
    {
        try
        {
            _index?.MarkSessionCovered(sessionId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            LogDegraded(ex);
        }
    }

    private DissectedPacket? Dissect(PacketRecord record) =>
        _pipeline is not null && record.Buffer is not null ? _pipeline.Run(record.Buffer, record.Id) : null;

    private void LogDegraded(Exception ex) =>
        _log.Write(new LogEntry(
            _clock.UtcNow,
            LogLevel.Warn,
            LogCategory,
            LogEvents.SearchIndexDegraded,
            $"搜索索引不可用，已降级全量扫描：{ex.Message}",
            ex));
}
