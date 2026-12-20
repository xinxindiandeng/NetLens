namespace NetLens.Kernel.Models;

/// <summary>流快照（服务/UI 只读）。</summary>
public sealed record FlowSnapshot(
    long Id,
    FlowKey Key,
    FlowState State,
    ProtocolId Application,
    DateTimeOffset StartAt,
    DateTimeOffset LastAt,
    long Packets,
    long BytesUp,
    long BytesDown,
    FlowMetrics Metrics,
    string? Host = null,
    string? Sni = null);
