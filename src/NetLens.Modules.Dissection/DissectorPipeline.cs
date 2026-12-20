namespace NetLens.Modules.Dissection;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;

/// <summary>逐层解析管线：按链路类型选根解析器、逐层递归、异常隔离、深度/节点上限。</summary>
public sealed class DissectorPipeline
{
    private const int LinkTypeEthernet = 1;
    private const int LinkTypeNullLoopback = 0;
    private const int LinkTypeRawIp = 101;
    private const int LinkTypeLinuxSll = 113;
    private const int LinkTypeIpv4 = 228;
    private const int LinkTypeIpv6 = 229;

    private readonly DissectorRegistry _registry;
    private readonly ILogSink _log;
    private readonly DissectionOptions _options;

    /// <summary>构造解析管线。</summary>
    public DissectorPipeline(DissectorRegistry registry, ILogSink? log = null, DissectionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        _log = log ?? NullLogSink.Instance;
        _options = options ?? new DissectionOptions();
    }

    /// <summary>解析一个包；单个解析器异常只产生 Malformed 节点与专家信息，绝不向外抛出。</summary>
    public DissectedPacket Run(PacketBuffer buffer, long packetId) => Run(buffer, packetId, _options);

    /// <summary>按指定选项解析一个包。</summary>
    public DissectedPacket Run(PacketBuffer buffer, long packetId, DissectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        var frame = buffer.Memory;
        var nodes = new List<ProtocolNode>(8);
        var parentIndexes = new List<int>(8);
        var rootProtocol = ResolveRoot(buffer.LinkType, frame.Span);
        var outcome = DissectionOutcome.Complete;
        var payloadOffset = 0;
        var payloadLength = 0;
        FlowKey? flowKey = null;

        if (rootProtocol == ProtocolId.Unknown)
        {
            // 未识别的链路类型/帧：先尝试可选兜底（外部工具按 DLT 与整帧解析），失败再回退未知节点。
            if (!TryFallback(frame, buffer.LinkType, packetId, options, nodes, parentIndexes, 0, frame.Length, null, null, null, ref outcome))
            {
                nodes.Add(CreateUnknownNode(0, frame.Length));
                parentIndexes.Add(-1);
                outcome = DissectionOutcome.Unknown;
            }
        }
        else
        {
            WalkLayers(frame, rootProtocol, packetId, options, nodes, parentIndexes, ref outcome, ref payloadOffset, ref payloadLength, ref flowKey);
            if (nodes.Count == 0)
            {
                // 根解析器因帧过短/不满足前置条件未产出节点：回退为未知协议节点，保证树非空。
                if (!TryFallback(frame, buffer.LinkType, packetId, options, nodes, parentIndexes, 0, frame.Length, null, null, null, ref outcome))
                {
                    nodes.Add(CreateUnknownNode(0, frame.Length));
                    parentIndexes.Add(-1);
                    outcome = DissectionOutcome.Unknown;
                }
            }
            else if (outcome != DissectionOutcome.Malformed && payloadLength > 0)
            {
                // 内置解析链在剩余载荷处无法继续（未知应用协议/未知 EtherType/分片等）：尝试兜底解析并挂到当前最深层节点下。
                TryFallback(frame, buffer.LinkType, packetId, options, nodes, parentIndexes, payloadOffset, payloadLength, null, null, flowKey, ref outcome);
            }
        }

        var root = BuildTree(nodes, parentIndexes);
        var layers = new Dictionary<string, ProtocolNode>(StringComparer.Ordinal);
        foreach (var node in root.Walk())
        {
            layers.TryAdd(node.FilterName, node);
        }

        return new DissectedPacket(
            packetId,
            root.Id,
            root,
            layers,
            payloadOffset,
            payloadLength,
            outcome,
            flowKey);
    }

    private void WalkLayers(
        ReadOnlyMemory<byte> frame,
        ProtocolId rootProtocol,
        long packetId,
        DissectionOptions options,
        List<ProtocolNode> nodes,
        List<int> parentIndexes,
        ref DissectionOutcome outcome,
        ref int payloadOffset,
        ref int payloadLength,
        ref FlowKey? flowKey)
    {
        var protocol = rootProtocol;
        var offset = 0;
        var length = frame.Length;
        var parentIndex = -1;
        int? srcPort = null;
        int? dstPort = null;
        var currentFlowKey = flowKey;

        while (protocol != ProtocolId.Unknown && length > 0)
        {
            if (nodes.Count >= options.MaxNodesPerPacket || parentIndexes.Count >= options.MaxDepth)
            {
                outcome = DissectionOutcome.Partial;
                _log.Write(new LogEntry(
                    DateTimeOffset.UtcNow,
                    LogLevel.Warn,
                    "NetLens.Modules.Dissection.DissectorPipeline",
                    LogEvents.DissectionLimitExceeded,
                    $"解析达到上限（节点 {nodes.Count}，深度 {parentIndexes.Count}），后续层已截断。",
                    PacketId: packetId));
                break;
            }

            if (!_registry.TryResolve(protocol, out var dissector))
            {
                payloadOffset = offset;
                payloadLength = length;
                break;
            }

            var context = new DissectionContext(frame, offset, length, parentIndex >= 0 ? nodes[parentIndex] : null, options, null, srcPort, dstPort, currentFlowKey);
            DissectionResult result;
            try
            {
                if (!dissector.CanDissect(in context))
                {
                    payloadOffset = offset;
                    payloadLength = length;
                    break;
                }

                result = dissector.Dissect(in context);
            }
            catch (Exception ex)
            {
                outcome = DissectionOutcome.Malformed;
                nodes.Add(CreateMalformedNode(protocol, offset, length, dissector.Metadata.FilterName, ex.Message, packetId));
                parentIndexes.Add(parentIndex);
                _log.Write(new LogEntry(
                    DateTimeOffset.UtcNow,
                    LogLevel.Warn,
                    "NetLens.Modules.Dissection.DissectorPipeline",
                    LogEvents.DissectorException,
                    $"解析器 {dissector.Metadata.FilterName} 异常：{ex.Message}",
                    ex,
                    PacketId: packetId));
                break;
            }

            nodes.Add(result.Node);
            parentIndexes.Add(parentIndex);
            var currentIndex = nodes.Count - 1;
            if (!result.IsComplete)
            {
                outcome = DissectionOutcome.Partial;
            }

            srcPort = result.SrcPort ?? srcPort;
            dstPort = result.DstPort ?? dstPort;
            currentFlowKey = result.FlowKey ?? currentFlowKey;
            flowKey = currentFlowKey;

            if (result.NextProtocol == ProtocolId.Unknown || result.NextLength <= 0)
            {
                payloadOffset = result.NextOffset;
                payloadLength = result.NextLength;
                break;
            }

            protocol = result.NextProtocol;
            offset = result.NextOffset;
            length = result.NextLength;
            parentIndex = currentIndex;
        }
    }

    /// <summary>
    /// 尝试未知协议兜底解析：仅在启用开关、剩余载荷非空且注册了兜底解析器时调用；
    /// 兜底实现抛出的异常只记日志并按“未命中”处理，不影响已解析出的内置层与树结构。
    /// </summary>
    private bool TryFallback(
        ReadOnlyMemory<byte> frame,
        int linkType,
        long packetId,
        DissectionOptions options,
        List<ProtocolNode> nodes,
        List<int> parentIndexes,
        int offset,
        int length,
        int? srcPort,
        int? dstPort,
        FlowKey? flowKey,
        ref DissectionOutcome outcome)
    {
        if (!options.EnableTSharkFallback || length <= 0 || !_registry.TryResolveFallback(out var fallback))
        {
            return false;
        }

        var parent = nodes.Count > 0 ? nodes[^1] : null;
        var context = new DissectionContext(frame, offset, length, parent, options, null, srcPort, dstPort, flowKey, linkType);
        try
        {
            if (!fallback.CanDissect(in context) || !fallback.TryDissect(in context, out var result))
            {
                return false;
            }

            nodes.Add(result.Node);
            parentIndexes.Add(parent is null ? -1 : nodes.Count - 2);
            outcome = outcome switch
            {
                DissectionOutcome.Partial or DissectionOutcome.Malformed => outcome,
                _ => result.IsComplete ? DissectionOutcome.Complete : DissectionOutcome.Partial,
            };
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Write(new LogEntry(
                DateTimeOffset.UtcNow,
                LogLevel.Warn,
                "NetLens.Modules.Dissection.DissectorPipeline",
                LogEvents.DissectorException,
                $"兜底解析器 {fallback.Metadata.FilterName} 异常：{ex.Message}",
                ex,
                PacketId: packetId));
            return false;
        }
    }

    private static ProtocolId ResolveRoot(int linkType, ReadOnlySpan<byte> frame)
    {
        switch (linkType)
        {
            case LinkTypeEthernet:
                return ProtocolId.Ethernet;
            case LinkTypeRawIp:
                return ResolveIpVersion(frame);
            case LinkTypeIpv4:
                return ProtocolId.Ipv4;
            case LinkTypeIpv6:
                return ProtocolId.Ipv6;
            case LinkTypeNullLoopback:
                return ProtocolId.NullLoopback;
            case LinkTypeLinuxSll:
                return ProtocolId.LinuxSll;
            default:
                return ProtocolId.Unknown;
        }
    }

    private static ProtocolId ResolveIpVersion(ReadOnlySpan<byte> frame)
    {
        if (frame.Length == 0)
        {
            return ProtocolId.Unknown;
        }

        var version = frame[0] >> 4;
        return version switch
        {
            4 => ProtocolId.Ipv4,
            6 => ProtocolId.Ipv6,
            _ => ProtocolId.Unknown,
        };
    }

    private static ProtocolNode BuildTree(List<ProtocolNode> nodes, List<int> parentIndexes)
    {
        var built = new ProtocolNode[nodes.Count];
        var children = new List<ProtocolNode>[nodes.Count];
        for (var i = 0; i < children.Length; i++)
        {
            children[i] = [];
        }

        // 管线是单链结构（每个父节点至多一个子节点），倒序构建即可保证父节点拿到已完成的子树；
        // 兜底解析器返回的节点自带子树（未进扁平节点表），合并时保留其内嵌子节点。
        for (var i = nodes.Count - 1; i >= 0; i--)
        {
            var embedded = nodes[i].Children;
            var attached = children[i];
            IReadOnlyList<ProtocolNode> merged = embedded.Count == 0
                ? attached
                : attached.Count == 0
                    ? embedded
                    : [.. embedded, .. attached];
            built[i] = nodes[i].WithChildren(merged);
            var parent = parentIndexes[i];
            if (parent >= 0)
            {
                children[parent].Add(built[i]);
            }
        }

        return built[0];
    }

    private static ProtocolNode CreateUnknownNode(int offset, int length) =>
        new(
            ProtocolId.Unknown,
            "data",
            "未知协议",
            offset,
            length,
            $"{length} 字节（未识别的链路类型或载荷）");

    private static ProtocolNode CreateMalformedNode(ProtocolId protocol, int offset, int length, string dissector, string reason, long packetId)
    {
        var expert = new ExpertInfo(
            "dissector.exception",
            dissector,
            ExpertSeverity.Error,
            "解析器异常",
            reason,
            packetId,
            Offset: offset,
            Length: length);
        return new ProtocolNode(
            protocol,
            "malformed",
            $"[Malformed] {protocol} 解析失败",
            offset,
            length,
            reason,
            experts: [expert]);
    }
}
