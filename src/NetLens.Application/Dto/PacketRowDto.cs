namespace NetLens.Application.Dto;

using NetLens.Kernel.Models;

/// <summary>包列表行 DTO（仅摘要信息，供表格展示）。</summary>
public sealed record PacketRowDto(
    long Id,
    long Sequence,
    DateTimeOffset Timestamp,
    ProtocolId TopProtocol,
    ProtocolId AppProtocol,
    string? Flow,
    int CapturedLength,
    int OriginalLength,
    PacketDirection Direction,
    PacketVerdict Verdict,
    int ExpertCount);
