namespace NetLens.Kernel.Models;

/// <summary>会话元数据。</summary>
public sealed record SessionInfo(
    long Id,
    string Name,
    CaptureMode Mode,
    CaptureSourceKind SourceKind,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    SessionState State,
    long PacketCount,
    long ByteCount,
    string? SourceFile = null);
