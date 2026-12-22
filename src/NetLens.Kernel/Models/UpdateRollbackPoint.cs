namespace NetLens.Kernel.Models;

/// <summary>回滚点（主文档 §3.8.1）。</summary>
/// <param name="Id">回滚点 ID。</param>
/// <param name="Version">版本。</param>
/// <param name="Mode">应用模式。</param>
/// <param name="CreatedAt">创建时间。</param>
/// <param name="BackupPath">备份目录路径。</param>
/// <param name="ComponentIds">涉及组件 ID。</param>
/// <param name="Files">文件条目。</param>
public sealed record UpdateRollbackPoint(
    Guid Id,
    SemanticVersion Version,
    UpdateApplyMode Mode,
    DateTimeOffset CreatedAt,
    string BackupPath,
    IReadOnlyList<string> ComponentIds,
    IReadOnlyList<UpdateFileEntry> Files);
