namespace NetLens.Services.Follow;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Dissection;
using NetLens.Modules.Flows;

/// <summary>
/// 追踪流服务：从已存储包按流 ID 重放解析并重组（TCP 双向字节 / UDP 数据报），不依赖进程内流表，跨进程可用。
/// </summary>
public sealed class FollowStreamService
{
    private readonly ISessionStore _store;
    private readonly DissectorPipeline _pipeline;

    /// <summary>构造追踪流服务。</summary>
    public FollowStreamService(ISessionStore store, DissectorPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(pipeline);
        _store = store;
        _pipeline = pipeline;
    }

    /// <summary>追踪指定流并返回格式化文本；流不存在抛 <see cref="NetLensException"/>（<c>follow.flow.not_found</c>）。</summary>
    public async Task<FollowStreamResult> FollowAsync(long sessionId, long flowId, FollowOptions? options, CancellationToken ct)
    {
        ValidateTarget(sessionId, flowId);
        var effective = options ?? new FollowOptions();
        var input = await BuildInputAsync(sessionId, flowId, effective, ct).ConfigureAwait(false);
        var text = StreamFollowFormatter.Format(input, new FollowFormatOptions(effective.Only, effective.IncludeHex, effective.MaxBytes));
        return new FollowStreamResult(
            flowId,
            input.Key,
            input.Application,
            text,
            input.Forward.Length,
            input.Reverse.Length,
            input.ForwardGaps.Count + input.ReverseGaps.Count,
            input.Datagrams.Count,
            input.PacketCount);
    }

    /// <summary>
    /// 取指定流单方向的重组载荷字节（TCP 重组 / UDP 数据报载荷顺序拼接），供载荷导出使用；
    /// 流不存在抛 <see cref="NetLensException"/>（<c>follow.flow.not_found</c>），与 <see cref="FollowAsync"/> 共用同一重放路径。
    /// </summary>
    /// <param name="sessionId">会话 ID。</param>
    /// <param name="flowId">流 ID。</param>
    /// <param name="direction">方向（正向 / 反向）。</param>
    /// <param name="maxBytes">该方向最多保留的载荷字节数（≤0 用默认 1 MB）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<FlowPayloadResult> GetPayloadAsync(long sessionId, long flowId, FlowDirection direction, int maxBytes, CancellationToken ct)
    {
        ValidateTarget(sessionId, flowId);
        var limit = maxBytes > 0 ? maxBytes : new FollowOptions().MaxBytes;
        var input = await BuildInputAsync(sessionId, flowId, new FollowOptions(Only: direction, MaxBytes: limit), ct).ConfigureAwait(false);
        var bytes = direction == FlowDirection.Forward ? input.Forward : input.Reverse;
        var gaps = direction == FlowDirection.Forward ? input.ForwardGaps.Count : input.ReverseGaps.Count;
        return new FlowPayloadResult(flowId, input.Key, input.Application, direction, bytes, gaps, input.PacketCount);
    }

    /// <summary>按会话与流 ID 加载包并构建追踪输入（TCP 重组 / UDP 数据报）；流不存在抛 <c>follow.flow.not_found</c>。</summary>
    private async Task<FollowStreamInput> BuildInputAsync(long sessionId, long flowId, FollowOptions options, CancellationToken ct)
    {
        var packets = await LoadFlowPacketsAsync(sessionId, flowId, ct).ConfigureAwait(false);
        if (packets.Count == 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "follow.flow.not_found", $"会话 {sessionId} 中不存在流 {flowId}。"));
        }

        var referenceKey = packets[0].FlowKey!.Value;
        return referenceKey.Transport == ProtocolId.Tcp
            ? BuildTcpInput(flowId, referenceKey, packets, options)
            : BuildDatagramInput(flowId, referenceKey, packets, options);
    }

    /// <summary>列出会话内全部流摘要（按流 ID 升序）。</summary>
    public async Task<IReadOnlyList<FlowSummary>> ListFlowsAsync(long sessionId, CancellationToken ct)
    {
        if (sessionId <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "follow.invalid_session", $"会话 ID 非法：{sessionId}。"));
        }

        var map = new Dictionary<long, FlowAccumulator>();
        long? after = null;
        while (true)
        {
            var count = 0;
            await foreach (var packet in _store.QueryPacketsAsync(new PacketQuery(sessionId, after, PacketQuery.MaxLimit), ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                after = packet.Sequence;
                count++;
                if (packet.FlowId is { } id && packet.FlowKey is { } key)
                {
                    if (!map.TryGetValue(id, out var accumulator))
                    {
                        accumulator = new FlowAccumulator(id, key, packet.Timestamp);
                        map[id] = accumulator;
                    }

                    accumulator.Add(packet);
                }
            }

            if (count < PacketQuery.MaxLimit)
            {
                break;
            }
        }

        var list = new List<FlowSummary>(map.Count);
        foreach (var accumulator in map.Values)
        {
            list.Add(accumulator.ToSummary());
        }

        list.Sort(static (left, right) => left.FlowId.CompareTo(right.FlowId));
        return list;
    }

    private static void ValidateTarget(long sessionId, long flowId)
    {
        if (sessionId <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "follow.invalid_session", $"会话 ID 非法：{sessionId}。"));
        }

        if (flowId <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "follow.invalid_flow", $"流 ID 非法：{flowId}。"));
        }
    }

    private async Task<List<PacketRecord>> LoadFlowPacketsAsync(long sessionId, long flowId, CancellationToken ct)
    {
        var packets = new List<PacketRecord>();
        long? after = null;
        while (true)
        {
            var count = 0;
            await foreach (var packet in _store.QueryPacketsAsync(new PacketQuery(sessionId, after, PacketQuery.MaxLimit, FlowId: flowId), ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                packets.Add(packet);
                after = packet.Sequence;
                count++;
            }

            if (count < PacketQuery.MaxLimit)
            {
                return packets;
            }
        }
    }

    private FollowStreamInput BuildTcpInput(long flowId, FlowKey referenceKey, List<PacketRecord> packets, FollowOptions options)
    {
        var tracker = new TcpStreamTracker();
        var forward = new BoundedBuffer(options.MaxBytes);
        var reverse = new BoundedBuffer(options.MaxBytes);
        var application = ProtocolId.Unknown;
        foreach (var packet in packets)
        {
            if (packet.AppProtocol != ProtocolId.Unknown)
            {
                application = packet.AppProtocol;
            }

            if (packet.Buffer is null || packet.FlowKey is not { } key)
            {
                continue;
            }

            var dissection = _pipeline.Run(packet.Buffer, packet.Id);
            var tcpNode = dissection.Layer("tcp");
            if (tcpNode is null || !TransportPayload.TryReadTcpSegment(tcpNode, packet.Buffer.Memory, packet.Timestamp, out var segment))
            {
                continue;
            }

            var direction = key == referenceKey ? FlowDirection.Forward : FlowDirection.Reverse;
            var result = tracker.OnSegment(direction, segment);
            var target = direction == FlowDirection.Forward ? forward : reverse;
            foreach (var chunk in result.NewData)
            {
                target.Append(chunk);
            }
        }

        return new FollowStreamInput(
            flowId,
            referenceKey,
            application,
            forward.Snapshot(),
            reverse.Snapshot(),
            [.. tracker.Forward.Gaps],
            [.. tracker.Reverse.Gaps],
            Array.Empty<UdpDatagram>(),
            packets.Count);
    }

    private FollowStreamInput BuildDatagramInput(long flowId, FlowKey referenceKey, List<PacketRecord> packets, FollowOptions options)
    {
        var datagrams = new List<UdpDatagram>();
        var forward = new BoundedBuffer(options.MaxBytes);
        var reverse = new BoundedBuffer(options.MaxBytes);
        var application = ProtocolId.Unknown;
        var collected = 0;
        foreach (var packet in packets)
        {
            if (packet.AppProtocol != ProtocolId.Unknown)
            {
                application = packet.AppProtocol;
            }

            if (collected >= options.MaxBytes || packet.Buffer is null || packet.FlowKey is not { } key)
            {
                continue;
            }

            var dissection = _pipeline.Run(packet.Buffer, packet.Id);
            var udpNode = dissection.Layer("udp");
            if (udpNode is null)
            {
                continue;
            }

            var payload = TransportPayload.ReadUdpPayload(udpNode, packet.Buffer.Memory);
            if (payload.IsEmpty)
            {
                continue;
            }

            var direction = key == referenceKey ? FlowDirection.Forward : FlowDirection.Reverse;
            var copy = payload.ToArray();
            collected += copy.Length;
            datagrams.Add(new UdpDatagram(datagrams.Count, direction, packet.Timestamp, copy));
            (direction == FlowDirection.Forward ? forward : reverse).Append(copy);
        }

        return new FollowStreamInput(
            flowId,
            referenceKey,
            application,
            forward.Snapshot(),
            reverse.Snapshot(),
            Array.Empty<StreamGap>(),
            Array.Empty<StreamGap>(),
            datagrams,
            packets.Count);
    }

    private sealed class BoundedBuffer
    {
        private readonly int _limit;
        private byte[] _data = [];
        private int _count;

        public BoundedBuffer(int limit)
        {
            _limit = Math.Max(0, limit);
        }

        public void Append(ReadOnlyMemory<byte> data)
        {
            var remaining = _limit - _count;
            if (remaining <= 0 || data.IsEmpty)
            {
                return;
            }

            var take = Math.Min(remaining, data.Length);
            if (_count + take > _data.Length)
            {
                Array.Resize(ref _data, Math.Max(_count + take, Math.Max(64, _data.Length * 2)));
            }

            data.Span[..take].CopyTo(_data.AsSpan(_count));
            _count += take;
        }

        public ReadOnlyMemory<byte> Snapshot() => _data.AsMemory(0, _count).ToArray();
    }

    private sealed class FlowAccumulator
    {
        private readonly long _flowId;
        private readonly FlowKey _key;
        private readonly DateTimeOffset _firstAt;
        private ProtocolId _application;
        private int _packets;
        private long _bytes;
        private DateTimeOffset _lastAt;

        public FlowAccumulator(long flowId, FlowKey key, DateTimeOffset firstAt)
        {
            _flowId = flowId;
            _key = key;
            _firstAt = firstAt;
            _lastAt = firstAt;
        }

        public void Add(PacketRecord packet)
        {
            _packets++;
            _bytes += packet.CapturedLength;
            _lastAt = packet.Timestamp;
            if (packet.AppProtocol != ProtocolId.Unknown)
            {
                _application = packet.AppProtocol;
            }
        }

        public FlowSummary ToSummary() => new(_flowId, _key, _application, _packets, _bytes, _firstAt, _lastAt);
    }
}
