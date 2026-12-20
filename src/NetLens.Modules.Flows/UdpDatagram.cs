namespace NetLens.Modules.Flows;

using NetLens.Kernel.Models;

/// <summary>UDP 数据报记录（负载为自有拷贝）。</summary>
public sealed record UdpDatagram(
    int Index,
    FlowDirection Direction,
    DateTimeOffset Timestamp,
    ReadOnlyMemory<byte> Payload);
