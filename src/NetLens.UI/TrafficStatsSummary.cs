namespace NetLens.UI;

using NetLens.Application.Dto;
using NetLens.Kernel.Models;

/// <summary>
/// 流量统计聚合（UI 规范 §26.4.10）：对当前包列表做纯计算，得到总量、方向、结论与按协议 / 流的排行；
/// 不做采样与持久化，切换列表或点刷新时重算即可。
/// </summary>
internal sealed class TrafficStatsSummary
{
    /// <summary>按协议汇总。</summary>
    /// <param name="Name">协议显示名。</param>
    /// <param name="Packets">包数。</param>
    /// <param name="Bytes">捕获字节数。</param>
    public sealed record ProtocolStat(string Name, int Packets, long Bytes);

    /// <summary>按流汇总。</summary>
    /// <param name="Flow">流标识。</param>
    /// <param name="Packets">包数。</param>
    /// <param name="Bytes">捕获字节数。</param>
    public sealed record FlowStat(string Flow, int Packets, long Bytes);

    /// <summary>包总数。</summary>
    public int Packets { get; init; }

    /// <summary>捕获字节总数。</summary>
    public long Bytes { get; init; }

    /// <summary>原始字节总数。</summary>
    public long OriginalBytes { get; init; }

    /// <summary>发送（Outbound）包数。</summary>
    public int Outbound { get; init; }

    /// <summary>接收（Inbound）包数。</summary>
    public int Inbound { get; init; }

    /// <summary>方向未知包数。</summary>
    public int UnknownDirection { get; init; }

    /// <summary>放行（Pass）包数。</summary>
    public int Passed { get; init; }

    /// <summary>拦截（Blocked）包数。</summary>
    public int Blocked { get; init; }

    /// <summary>改写（Modified）包数。</summary>
    public int Modified { get; init; }

    /// <summary>丢弃（Dropped）包数。</summary>
    public int Dropped { get; init; }

    /// <summary>专家提示总数。</summary>
    public int ExpertTotal { get; init; }

    /// <summary>按协议汇总（按字节数降序）。</summary>
    public IReadOnlyList<ProtocolStat> ByProtocol { get; init; } = [];

    /// <summary>按流汇总（按字节数降序）。</summary>
    public IReadOnlyList<FlowStat> ByFlow { get; init; } = [];

    /// <summary>汇总当前包列表；空集合返回全零结果。</summary>
    /// <param name="packets">包行集合（可空）。</param>
    public static TrafficStatsSummary Compute(IEnumerable<PacketRowDto>? packets)
    {
        if (packets is null)
        {
            return new TrafficStatsSummary();
        }

        var list = packets as IReadOnlyCollection<PacketRowDto> ?? packets.ToList();
        if (list.Count == 0)
        {
            return new TrafficStatsSummary();
        }

        var packetsCount = 0;
        long bytes = 0;
        long originalBytes = 0;
        var outbound = 0;
        var inbound = 0;
        var unknownDirection = 0;
        var passed = 0;
        var blocked = 0;
        var modified = 0;
        var dropped = 0;
        var experts = 0;
        var protocolCounts = new Dictionary<string, (int Packets, long Bytes)>(StringComparer.Ordinal);
        var flowCounts = new Dictionary<string, (int Packets, long Bytes)>(StringComparer.Ordinal);
        foreach (var packet in list)
        {
            packetsCount++;
            bytes += packet.CapturedLength;
            originalBytes += packet.OriginalLength;
            experts += packet.ExpertCount;
            switch (packet.Direction)
            {
                case PacketDirection.Outbound:
                    outbound++;
                    break;
                case PacketDirection.Inbound:
                    inbound++;
                    break;
                default:
                    unknownDirection++;
                    break;
            }

            switch (packet.Verdict)
            {
                case PacketVerdict.Pass:
                    passed++;
                    break;
                case PacketVerdict.Blocked:
                    blocked++;
                    break;
                case PacketVerdict.Modified:
                    modified++;
                    break;
                case PacketVerdict.Dropped:
                    dropped++;
                    break;
                default:
                    break;
            }

            var protocol = TrafficAnalysis.ProtoLabel(packet);
            protocolCounts[protocol] = protocolCounts.TryGetValue(protocol, out var existingProtocol)
                ? (existingProtocol.Packets + 1, existingProtocol.Bytes + packet.CapturedLength)
                : (1, packet.CapturedLength);
            var flow = string.IsNullOrEmpty(packet.Flow) ? "—" : packet.Flow;
            flowCounts[flow] = flowCounts.TryGetValue(flow, out var existingFlow)
                ? (existingFlow.Packets + 1, existingFlow.Bytes + packet.CapturedLength)
                : (1, packet.CapturedLength);
        }

        return new TrafficStatsSummary
        {
            Packets = packetsCount,
            Bytes = bytes,
            OriginalBytes = originalBytes,
            Outbound = outbound,
            Inbound = inbound,
            UnknownDirection = unknownDirection,
            Passed = passed,
            Blocked = blocked,
            Modified = modified,
            Dropped = dropped,
            ExpertTotal = experts,
            ByProtocol =
            [
                .. protocolCounts
                    .Select(static pair => new ProtocolStat(pair.Key, pair.Value.Packets, pair.Value.Bytes))
                    .OrderByDescending(static stat => stat.Bytes)
                    .ThenByDescending(static stat => stat.Packets)
                    .ThenBy(static stat => stat.Name, StringComparer.Ordinal),
            ],
            ByFlow =
            [
                .. flowCounts
                    .Select(static pair => new FlowStat(pair.Key, pair.Value.Packets, pair.Value.Bytes))
                    .OrderByDescending(static stat => stat.Bytes)
                    .ThenByDescending(static stat => stat.Packets)
                    .ThenBy(static stat => stat.Flow, StringComparer.Ordinal),
            ],
        };
    }
}
