namespace NetLens.Services.Exchange;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Modules.Dissection;
using NetLens.Modules.Flows;

/// <summary>
/// 会话内 HTTP 会话读取器：按会话包顺序重放 TCP 重组并喂入 <see cref="HttpSessionAssembler"/>，
/// 按流首包时间排序后为会话分配确定性 ID（1..N），再按条件过滤。
/// </summary>
internal sealed class ExchangeReader
{
    private readonly ISessionStore _store;
    private readonly DissectorPipeline _pipeline;

    /// <summary>构造读取器。</summary>
    public ExchangeReader(ISessionStore store, DissectorPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(pipeline);
        _store = store;
        _pipeline = pipeline;
    }

    /// <summary>读取并拼装符合查询条件的会话。</summary>
    public async Task<IReadOnlyList<Exchange>> ReadAsync(ExchangeQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var assembler = new HttpSessionAssembler();
        var flows = new Dictionary<long, FlowReplay>();
        long? after = null;
        while (true)
        {
            var scanned = 0;
            await foreach (var packet in _store.QueryPacketsAsync(new PacketQuery(query.SessionId, after, PacketQuery.MaxLimit, FlowId: query.FlowId), ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                after = packet.Sequence;
                scanned++;
                if (packet.FlowId is { } flowId && packet.FlowKey is { } key && key.Transport == ProtocolId.Tcp)
                {
                    ReplayPacket(assembler, flows, flowId, key, packet);
                }
            }

            if (scanned < PacketQuery.MaxLimit)
            {
                break;
            }
        }

        var orderedFlows = new List<FlowReplay>(flows.Values);
        orderedFlows.Sort(static (left, right) =>
        {
            var byTime = left.FirstAt.CompareTo(right.FirstAt);
            return byTime != 0 ? byTime : left.FlowId.CompareTo(right.FlowId);
        });
        var exchanges = new List<Exchange>();
        foreach (var flow in orderedFlows)
        {
            exchanges.AddRange(assembler.FlushIncomplete(flow.FlowId));
        }

        AssignIds(exchanges);
        await MarkOriginAsync(exchanges, query.SessionId, ct).ConfigureAwait(false);
        return Filter(exchanges, query);
    }

    /// <summary>代理会话（<see cref="CaptureMode.Proxy"/> 或 <see cref="CaptureSourceKind.Proxy"/>）重组的会话标注来源为 <see cref="ExchangeOrigin.Proxy"/>。</summary>
    private async Task MarkOriginAsync(List<Exchange> exchanges, long sessionId, CancellationToken ct)
    {
        var session = await _store.GetSessionAsync(sessionId, ct).ConfigureAwait(false);
        if (session is null || (session.Mode != CaptureMode.Proxy && session.SourceKind != CaptureSourceKind.Proxy))
        {
            return;
        }

        foreach (var exchange in exchanges)
        {
            exchange.Origin = ExchangeOrigin.Proxy;
        }
    }

    private void ReplayPacket(HttpSessionAssembler assembler, Dictionary<long, FlowReplay> flows, long flowId, FlowKey key, PacketRecord packet)
    {
        if (!flows.TryGetValue(flowId, out var flow))
        {
            flow = new FlowReplay(flowId, key, packet.Timestamp);
            flows[flowId] = flow;
            assembler.BeginFlow(flowId, key);
        }

        if (packet.Buffer is null)
        {
            return;
        }

        var dissection = _pipeline.Run(packet.Buffer, packet.Id);
        var tcpNode = dissection.Layer("tcp");
        if (tcpNode is null || !TransportPayload.TryReadTcpSegment(tcpNode, packet.Buffer.Memory, packet.Timestamp, out var segment))
        {
            return;
        }

        var direction = key == flow.ReferenceKey ? FlowDirection.Forward : FlowDirection.Reverse;
        var result = flow.Tracker.OnSegment(direction, segment);
        foreach (var chunk in result.NewData)
        {
            assembler.OnStreamData(flowId, direction, chunk, packet.Timestamp);
        }
    }

    private static void AssignIds(List<Exchange> exchanges)
    {
        long id = 0;
        foreach (var exchange in exchanges)
        {
            exchange.Id = ++id;
        }
    }

    private static List<Exchange> Filter(List<Exchange> exchanges, ExchangeQuery query)
    {
        var limit = Math.Max(1, query.MaxLimit);
        var result = new List<Exchange>();
        foreach (var exchange in exchanges)
        {
            if (exchange.Id == 0)
            {
                continue;
            }

            if (query.FlowId is { } flowId && exchange.FlowId != flowId)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(query.Method) && !string.Equals(exchange.Request.Method, query.Method, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (query.StatusCode is { } status && exchange.Response?.StatusCode != status)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(query.HostContains) && !exchange.Request.Host.Contains(query.HostContains, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(query.PathContains) && !exchange.Request.Path.Contains(query.PathContains, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            result.Add(exchange);
            if (result.Count >= limit)
            {
                break;
            }
        }

        return result;
    }

    private sealed class FlowReplay
    {
        public FlowReplay(long flowId, FlowKey referenceKey, DateTimeOffset firstAt)
        {
            FlowId = flowId;
            ReferenceKey = referenceKey;
            FirstAt = firstAt;
        }

        public long FlowId { get; }

        public FlowKey ReferenceKey { get; }

        public DateTimeOffset FirstAt { get; }

        public TcpStreamTracker Tracker { get; } = new();
    }
}
