namespace NetLens.Application.Dto;

using NetLens.Kernel.Models;

/// <summary>流摘要 DTO（流列表展示）。</summary>
public sealed record FlowSummaryDto(
    long FlowId,
    string FlowKey,
    ProtocolId Application,
    int Packets,
    long Bytes,
    DateTimeOffset FirstAt,
    DateTimeOffset LastAt);
