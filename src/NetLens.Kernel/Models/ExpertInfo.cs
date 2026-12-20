namespace NetLens.Kernel.Models;

/// <summary>专家信息（异常/提示）。</summary>
public sealed record ExpertInfo(
    string Id,
    string Dissector,
    ExpertSeverity Severity,
    string Summary,
    string? Detail = null,
    long PacketId = 0,
    long? FlowId = null,
    int? Offset = null,
    int? Length = null,
    string? SuggestedFilter = null);
