namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>导出器契约（只写流，不接触路径/UI）。</summary>
public interface IExporter
{
    /// <summary>导出器标识（如 <c>pcapng</c>）。</summary>
    string Id { get; }

    /// <summary>显示名称。</summary>
    string DisplayName { get; }

    /// <summary>文件扩展名（含点）。</summary>
    string FileExtension { get; }

    /// <summary>执行导出。</summary>
    ValueTask ExportAsync(ExportRequest request, Stream output, CancellationToken ct);
}
