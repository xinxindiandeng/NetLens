namespace NetLens.Application.Dto;

using NetLens.Kernel.Models;

/// <summary>导入结果 DTO。</summary>
public sealed record ImportResultDto(
    long SessionId,
    string Name,
    CaptureMode Mode,
    CaptureSourceKind SourceKind,
    long PacketCount,
    long ByteCount,
    string? SourceFile);

/// <summary>导出结果 DTO。</summary>
public sealed record ExportResultDto(
    long SessionId,
    ExportFormat Format,
    string OutputPath,
    long ByteCount);
