namespace NetLens.Application.Dto;

/// <summary>载荷导出结果 DTO（目标类型/ID、方向、格式、绝对路径、载荷与文件字节数）。</summary>
/// <param name="Target">目标类型：<c>packet</c> / <c>flow</c>。</param>
/// <param name="TargetId">目标 ID（包 ID 或流 ID）。</param>
/// <param name="Direction">流方向：<c>forward</c> / <c>reverse</c>；单包导出为 <c>null</c>。</param>
/// <param name="Format">载荷导出格式（小写：<c>hex</c> / <c>base64</c> / <c>raw</c> / <c>text</c>）。</param>
/// <param name="OutputPath">输出文件绝对路径。</param>
/// <param name="PayloadBytes">载荷原始字节数。</param>
/// <param name="FileBytes">写出文件字节数。</param>
public sealed record PayloadExportDto(
    string Target,
    long TargetId,
    string? Direction,
    string Format,
    string OutputPath,
    int PayloadBytes,
    long FileBytes);
