namespace NetLens.Application.Dto;

using NetLens.Kernel.Models;

/// <summary>会话列表/详情 DTO（只暴露稳定字段，不泄漏内核模型引用）。</summary>
public sealed record SessionDto(
    long Id,
    string Name,
    CaptureMode Mode,
    CaptureSourceKind SourceKind,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    SessionState State,
    long PacketCount,
    long ByteCount,
    string? SourceFile);
