namespace NetLens.Modules.Flows;

using NetLens.Kernel.Models;

/// <summary>追踪流输入：流键、双向重组结果（TCP 字节 + 缺口，或 UDP 数据报）。</summary>
public sealed record FollowStreamInput(
    long FlowId,
    FlowKey Key,
    ProtocolId Application,
    ReadOnlyMemory<byte> Forward,
    ReadOnlyMemory<byte> Reverse,
    IReadOnlyList<StreamGap> ForwardGaps,
    IReadOnlyList<StreamGap> ReverseGaps,
    IReadOnlyList<UdpDatagram> Datagrams,
    int PacketCount);
