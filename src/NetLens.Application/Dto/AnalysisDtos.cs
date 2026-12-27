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

/// <summary>洞察 DTO（F111 / F114）：服务层 <see cref="AnalysisInsight"/> 的应用层投影，证据沿用内核 <see cref="EvidenceRef"/>。</summary>
/// <param name="Id">洞察 Id。</param>
/// <param name="Kind">分析类型。</param>
/// <param name="Severity">严重度。</param>
/// <param name="Title">标题。</param>
/// <param name="Summary">摘要。</param>
/// <param name="RootCause">根因假设（可空）。</param>
/// <param name="SuggestedFix">建议修复（可空）。</param>
/// <param name="Confidence">置信度（0~1）。</param>
/// <param name="Evidence">引用证据。</param>
/// <param name="Engine">产出引擎。</param>
/// <param name="ModelId">模型标识（可空）。</param>
/// <param name="At">产出时间。</param>
public sealed record AnalysisInsightDto(
    string Id,
    AnalysisKind Kind,
    InsightSeverity Severity,
    string Title,
    string Summary,
    string? RootCause,
    string? SuggestedFix,
    double Confidence,
    IReadOnlyList<EvidenceRef> Evidence,
    AnalysisRunKind Engine,
    string? ModelId,
    DateTimeOffset At);
