namespace NetLens.Modules.Flows;

using NetLens.Kernel.Models;

/// <summary>流表入参：一个已解析包所属流键、应用协议与可选传输层负载。</summary>
public sealed record FlowPacket(
    FlowKey Key,
    ProtocolId Application,
    DateTimeOffset Timestamp,
    int Bytes,
    TcpSegment? Tcp = null,
    ReadOnlyMemory<byte> UdpPayload = default);
