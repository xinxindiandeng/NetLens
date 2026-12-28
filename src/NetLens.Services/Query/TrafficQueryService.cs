namespace NetLens.Services.Query;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Dissection;
using NetLens.Services.Exchange;

/// <summary>流量查询服务：UI/用例唯一读入口（按 Sequence 游标分页，可选显示过滤器）。</summary>
public sealed class TrafficQueryService
{
    private const int FilterScanBatch = 256;

    private readonly ISessionStore _store;
    private readonly DissectorPipeline? _pipeline;

    /// <summary>构造查询服务；执行显示过滤时需要解析管线以重放协议树。</summary>
    public TrafficQueryService(ISessionStore store, DissectorPipeline? pipeline = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _pipeline = pipeline;
    }

    /// <summary>按包 ID 取包。</summary>
    public ValueTask<PacketRecord?> GetPacketAsync(long packetId, CancellationToken ct) =>
        _store.GetPacketAsync(packetId, ct);

    /// <summary>读取会话元数据（会话不存在返回 <c>null</c>；仅供只读编排校验，不直接暴露存储）。</summary>
    public ValueTask<SessionInfo?> GetSessionAsync(long sessionId, CancellationToken ct) =>
        _store.GetSessionAsync(sessionId, ct);

    /// <summary>按序号游标分页查询包（Sequence 升序）。</summary>
    public IAsyncEnumerable<PacketRecord> QueryPacketsAsync(PacketQuery query, CancellationToken ct) =>
        _store.QueryPacketsAsync(query, ct);

    /// <summary>按序号游标分页查询包并应用可选显示过滤器（过滤在分页前生效）。</summary>
    public IAsyncEnumerable<PacketRecord> QueryPacketsAsync(PacketQuery query, ICompiledFilter? filter, CancellationToken ct) =>
        filter is null ? _store.QueryPacketsAsync(query, ct) : FilteredAsync(query, filter, ct);

    /// <summary>统计会话包数。</summary>
    public ValueTask<int> CountPacketsAsync(long sessionId, CancellationToken ct) =>
        _store.CountPacketsAsync(sessionId, ct);

    /// <summary>
    /// 读取单包 HTTP 摘要（仅 HTTP/1.x 文本报文与 HTTP/2 可解头部可得；非 HTTP 包或未配置解析管线返回 <c>null</c>）。
    /// 等价于 <see cref="ReadRowSummary"/> 的 <c>Http</c> 部分。
    /// </summary>
    /// <param name="record">包记录（需带原始帧缓冲）。</param>
    public HttpPacketSummary? ReadHttpSummary(PacketRecord record) => ReadRowSummary(record).Http;

    /// <summary>
    /// 读取单包列表摘要（重放解析管线提取）：HTTP 摘要（HTTP/1.x 与 HTTP/2 可解头部）、TLS SNI、DNS 查询名、
    /// 端点地址 / 端口（含 ARP 等非 IP 帧）与信息列文本（解析树最具体节点摘要）。
    /// 无解析管线或无原始帧缓冲时返回 <see cref="PacketRowSummary.Empty"/>。
    /// </summary>
    /// <param name="record">包记录（需带原始帧缓冲）。</param>
    public PacketRowSummary ReadRowSummary(PacketRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (_pipeline is null || record.Buffer is null)
        {
            return PacketRowSummary.Empty;
        }

        return PacketRowSummaryReader.Read(_pipeline.Run(record.Buffer, record.Id));
    }

    /// <summary>便捷方法：取会话内全部包（供导出/统计内部使用，仍按页读取）。</summary>
    public async IAsyncEnumerable<PacketRecord> EnumerateSessionAsync(long sessionId, [EnumeratorCancellation] CancellationToken ct)
    {
        long? after = null;
        while (true)
        {
            var count = 0;
            await foreach (var packet in _store.QueryPacketsAsync(new PacketQuery(sessionId, after, PacketQuery.MaxLimit), ct).ConfigureAwait(false))
            {
                count++;
                after = packet.Sequence;
                yield return packet;
            }

            if (count < PacketQuery.MaxLimit)
            {
                yield break;
            }
        }
    }

    /// <summary>
    /// 查询会话内 HTTP 会话：按会话包顺序重放 TCP 重组并拼装请求/响应（ID 在会话内按流首包时间确定性分配）。
    /// </summary>
    public async IAsyncEnumerable<Exchange> QueryExchangesAsync(ExchangeQuery query, [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        ValidateSessionId(query.SessionId);
        var reader = CreateExchangeReader();
        var exchanges = await reader.ReadAsync(query, ct).ConfigureAwait(false);
        foreach (var exchange in exchanges)
        {
            ct.ThrowIfCancellationRequested();
            yield return exchange;
        }
    }

    /// <summary>按会话内会话 ID 取单条会话；不存在返回 <c>null</c>。</summary>
    public async Task<Exchange?> GetExchangeAsync(long sessionId, long exchangeId, CancellationToken ct)
    {
        ValidateSessionId(sessionId);
        if (exchangeId <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "exchange.invalid_id", $"会话 ID 非法：{exchangeId}。"));
        }

        var reader = CreateExchangeReader();
        var exchanges = await reader.ReadAsync(new ExchangeQuery(sessionId), ct).ConfigureAwait(false);
        foreach (var exchange in exchanges)
        {
            if (exchange.Id == exchangeId)
            {
                return exchange;
            }
        }

        return null;
    }

    private static void ValidateSessionId(long sessionId)
    {
        if (sessionId <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "exchange.invalid_session", $"会话 ID 非法：{sessionId}。"));
        }
    }

    private ExchangeReader CreateExchangeReader()
    {
        var pipeline = _pipeline ?? throw new NetLensException(new ErrorInfo(
            ErrorKind.Internal,
            "exchange.no_dissector",
            "未配置解析管线，无法拼装 HTTP 会话。"));
        return new ExchangeReader(_store, pipeline);
    }

    private async IAsyncEnumerable<PacketRecord> FilteredAsync(PacketQuery query, ICompiledFilter filter, [EnumeratorCancellation] CancellationToken ct)
    {
        var pipeline = _pipeline ?? throw new NetLensException(new ErrorInfo(
            ErrorKind.Internal,
            "query.filter.no_dissector",
            "未配置解析管线，无法执行依赖解析字段的显示过滤。"));
        var limit = query.EffectiveLimit;
        var matched = 0;
        long? cursor = query.AfterSequence;
        while (matched < limit)
        {
            var scanned = 0;
            var page = new PacketQuery(query.SessionId, cursor, FilterScanBatch, query.AppProtocol, query.Direction, query.FlowId);
            await foreach (var record in _store.QueryPacketsAsync(page, ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                scanned++;
                cursor = record.Sequence;
                var dissection = record.Buffer is null ? null : pipeline.Run(record.Buffer, record.Id);
                var context = new FilterEvalContext(record, dissection, null);
                if (!filter.Matches(in context))
                {
                    continue;
                }

                matched++;
                yield return record;
                if (matched >= limit)
                {
                    yield break;
                }
            }

            if (scanned < FilterScanBatch)
            {
                yield break;
            }
        }
    }
}
