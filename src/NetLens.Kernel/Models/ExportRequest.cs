namespace NetLens.Kernel.Models;

/// <summary>导出请求（导出器只写流，不接触路径与 UI）。</summary>
public sealed record ExportRequest(
    long SessionId,
    ExportFormat Format,
    IReadOnlyList<long>? PacketIds = null,
    bool IncludeBodies = true);
