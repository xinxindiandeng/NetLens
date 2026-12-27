namespace NetLens.Application.Dto;

using NetLens.Kernel.Models;

/// <summary>流式分析事件 DTO（F109）：服务层 <see cref="AnalysisStreamEvent"/> 的应用层投影，UI 只认这一层。</summary>
/// <param name="Kind">事件类型。</param>
/// <param name="Insight">洞察（可空）。</param>
/// <param name="Text">文本增量（可空）。</param>
/// <param name="Progress">进度（可空）。</param>
/// <param name="Warning">警告文本（可空）。</param>
/// <param name="ErrorCode">错误码（可空，取 <c>ErrorInfo.Code</c>）。</param>
public sealed record AnalysisStreamEventDto(
    AnalysisStreamEventKind Kind,
    AnalysisInsight? Insight = null,
    string? Text = null,
    AnalysisProgress? Progress = null,
    string? Warning = null,
    string? ErrorCode = null);
