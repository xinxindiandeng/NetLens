namespace NetLens.Application.Dto;

/// <summary>取值器值定义（UI 规范 §26.4.8：从封包取值 / 简单值 / 表达式）。</summary>
/// <param name="Name">值名称（唯一）。</param>
/// <param name="Kind">来源类型：<c>packet</c> / <c>literal</c> / <c>expression</c>。</param>
/// <param name="Offset">封包起始偏移（仅 packet）。</param>
/// <param name="Length">读取长度（仅 packet）。</param>
/// <param name="ValueKind">数据类型：<c>integer</c> / <c>float</c> / <c>bytearray</c> / <c>text</c>。</param>
/// <param name="Content">简单值内容（仅 literal）。</param>
/// <param name="Expression">表达式文本（仅 expression）。</param>
public sealed record ValueItemDto(
    string Name,
    string Kind,
    int Offset = 0,
    int Length = 0,
    string ValueKind = "integer",
    string? Content = null,
    string? Expression = null);

/// <summary>单个值的求值结果（含逐行失败原因，供取值器面板标红）。</summary>
/// <param name="Name">值名称。</param>
/// <param name="Success">是否求值成功。</param>
/// <param name="Value">复制文本（成功时）。</param>
/// <param name="Display">展示文本（成功时）。</param>
/// <param name="Error">失败原因（失败时）。</param>
public sealed record ValueEvaluationDto(
    string Name,
    bool Success,
    string? Value = null,
    string? Display = null,
    string? Error = null);
