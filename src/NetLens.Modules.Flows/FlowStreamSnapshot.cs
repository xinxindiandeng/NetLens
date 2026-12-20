namespace NetLens.Modules.Flows;

using NetLens.Kernel.Models;

/// <summary>流内容快照（TCP 双向连续字节与缺口；UDP 数据报列表）。</summary>
public sealed record FlowStreamSnapshot(
    FlowSnapshot Flow,
    FlowKey ReferenceKey,
    ReadOnlyMemory<byte> Forward,
    ReadOnlyMemory<byte> Reverse,
    IReadOnlyList<StreamGap> ForwardGaps,
    IReadOnlyList<StreamGap> ReverseGaps,
    IReadOnlyList<UdpDatagram> Datagrams);
