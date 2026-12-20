namespace NetLens.Services.Follow;

using NetLens.Kernel.Models;

/// <summary>会话内流摘要（由已存储包聚合，跨进程可用）。</summary>
public sealed record FlowSummary(
    long FlowId,
    FlowKey Key,
    ProtocolId Application,
    int Packets,
    long Bytes,
    DateTimeOffset FirstAt,
    DateTimeOffset LastAt);
