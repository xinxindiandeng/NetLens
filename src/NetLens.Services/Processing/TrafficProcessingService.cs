namespace NetLens.Services.Processing;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Modules.Capture;
using NetLens.Modules.Dissection;
using NetLens.Modules.Flows;

/// <summary>
/// 会话级包处理管线：按序分配序号 → 池化缓冲 → 解析 → 流归属 → 追加存储。
/// 只接受已按到达顺序排列的批次；序号由 <see cref="CaptureSequencer"/> 唯一分配。
/// </summary>
public sealed class TrafficProcessingService
{
    private readonly long _sessionId;
    private readonly ISessionStore _store;
    private readonly PacketBufferPool _pool;
    private readonly DissectorPipeline _pipeline;
    private readonly FlowTable _flows;
    private readonly CaptureSequencer _sequencer;
    private readonly ILogSink _log;
    private long _packets;
    private long _bytes;
    private long _batches;
    private long _dissectionErrors;

    /// <summary>构造会话级处理服务。</summary>
    public TrafficProcessingService(
        long sessionId,
        ISessionStore store,
        PacketBufferPool pool,
        DissectorPipeline pipeline,
        FlowTable flows,
        CaptureSequencer sequencer,
        ILogSink? log = null)
    {
        _sessionId = sessionId;
        _store = store;
        _pool = pool;
        _pipeline = pipeline;
        _flows = flows;
        _sequencer = sequencer;
        _log = log ?? NullLogSink.Instance;
    }

    /// <summary>当前指标快照。</summary>
    public PipelineMetrics Metrics => new(_packets, _bytes, _batches, 0, _dissectionErrors);

    /// <summary>处理一批原始包并写入会话存储；失败时释放本批已租用的缓冲。</summary>
    /// <param name="batch">按到达顺序排列的原始包批次。</param>
    /// <param name="ct">取消令牌。</param>
    /// <param name="onStored">可选的提交后回调（宿主实时显示用）：仅在存储成功后调用，收到的记录已剥离缓冲引用（Buffer=null），异常被忽略。</param>
    public async ValueTask IngestAsync(IReadOnlyList<RawPacket> batch, CancellationToken ct, Action<PacketRecord>? onStored = null)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Count == 0)
        {
            return;
        }

        var records = new List<PacketRecord>(batch.Count);
        try
        {
            foreach (var raw in batch)
            {
                ct.ThrowIfCancellationRequested();
                records.Add(ProcessOne(raw));
            }

            await _store.AppendPacketsAsync(_sessionId, records, ct).ConfigureAwait(false);
            _batches++;
        }
        catch
        {
            foreach (var record in records)
            {
                record.Buffer?.Release();
            }

            throw;
        }

        if (onStored is null)
        {
            return;
        }

        // 回调发生在写入成功之后：存储层可能已释放/接管缓冲，因此传给观察者的是剥离了 Buffer 的轻量副本。
        foreach (var record in records)
        {
            try
            {
                onStored(record with { Buffer = null });
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
                // 观察者（如控制台输出）失败不得影响抓包主链路与已落库数据。
            }
        }
    }

    private PacketRecord ProcessOne(RawPacket raw)
    {
        var sequence = _sequencer.Next();
        var buffer = _pool.Rent(raw.Data.Span, raw);
        buffer.Id = sequence;
        var dissected = _pipeline.Run(buffer, sequence);
        var application = ResolveApplication(dissected);
        var flowId = TrackFlow(dissected, application, raw, buffer);
        var experts = CollectExperts(dissected);
        if (dissected.Outcome == DissectionOutcome.Malformed)
        {
            _dissectionErrors++;
        }

        _packets++;
        _bytes += buffer.CapturedLength;
        return new PacketRecord
        {
            // Id 由存储层分配全局唯一值（跨会话不冲突）；Sequence 才是会话内顺序事实源。
            Id = 0,
            SessionId = _sessionId,
            Sequence = sequence,
            Buffer = buffer,
            FlowKey = dissected.FlowKey,
            FlowId = flowId,
            TopProtocol = dissected.TopProtocol,
            AppProtocol = application,
            Verdict = PacketVerdict.Pass,
            Experts = experts,
            Timestamp = raw.Timestamp,
            CapturedLength = buffer.CapturedLength,
            OriginalLength = buffer.OriginalLength,
            Direction = raw.Direction,
            SourceKind = raw.SourceKind,
            Ownership = raw.Ownership,
            LinkType = raw.LinkType,
        };
    }

    private long? TrackFlow(DissectedPacket dissected, ProtocolId application, RawPacket raw, PacketBuffer buffer)
    {
        if (dissected.FlowKey is not { } flowKey)
        {
            return null;
        }

        var packet = BuildFlowPacket(flowKey, application, raw, buffer, dissected);
        return _flows.Ingest(packet).Id;
    }

    private static FlowPacket BuildFlowPacket(FlowKey flowKey, ProtocolId application, RawPacket raw, PacketBuffer buffer, DissectedPacket dissected)
    {
        var frame = buffer.Memory;
        var tcpNode = dissected.Layer("tcp");
        if (tcpNode is not null && TransportPayload.TryReadTcpSegment(tcpNode, frame, raw.Timestamp, out var segment))
        {
            return new FlowPacket(flowKey, application, raw.Timestamp, buffer.CapturedLength, segment, ReadOnlyMemory<byte>.Empty);
        }

        var udpNode = dissected.Layer("udp");
        var udpPayload = udpNode is null ? ReadOnlyMemory<byte>.Empty : TransportPayload.ReadUdpPayload(udpNode, frame);
        return new FlowPacket(flowKey, application, raw.Timestamp, buffer.CapturedLength, null, udpPayload);
    }

    private static ProtocolId ResolveApplication(DissectedPacket dissected)
    {
        foreach (var node in dissected.Walk())
        {
            if (node.Id is ProtocolId.Http1 or ProtocolId.Http2 or ProtocolId.Tls or ProtocolId.Dns or ProtocolId.Quic)
            {
                return node.Id;
            }
        }

        return ProtocolId.Unknown;
    }

    private static IReadOnlyList<ExpertInfo> CollectExperts(DissectedPacket dissected)
    {
        List<ExpertInfo>? list = null;
        foreach (var node in dissected.Walk())
        {
            if (node.Experts.Count == 0)
            {
                continue;
            }

            list ??= [];
            list.AddRange(node.Experts);
        }

        return list ?? (IReadOnlyList<ExpertInfo>)Array.Empty<ExpertInfo>();
    }
}
