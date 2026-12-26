namespace NetLens.Application.Dto;

/// <summary>知识查询请求 DTO（模式 / 问题 / 包 / 协议 / 字段 / 主题 / 润色开关与条数上限）。</summary>
/// <param name="Mode">模式：<c>traits</c> / <c>search</c> / <c>ask</c> / <c>fieldhelp</c> / <c>learningpath</c>。</param>
/// <param name="Question">问题文本（ask / search / fieldhelp 用）。</param>
/// <param name="PacketId">包 ID（traits 用）。</param>
/// <param name="Protocol">协议过滤（如 tcp / dns / tls，可空）。</param>
/// <param name="FieldFilterName">字段名（fieldhelp 用）。</param>
/// <param name="FieldValue">字段值（fieldhelp 可选）。</param>
/// <param name="TopicId">主题 ID（learningpath 可选）。</param>
/// <param name="AllowLlm">是否允许 LLM 润色（默认 false，离线优先）。</param>
/// <param name="MaxCitations">引用上限（默认 6）。</param>
/// <param name="MaxTraits">特性上限（默认 8）。</param>
public sealed record PacketKnowledgeQueryDto(
    string Mode,
    string? Question = null,
    long? PacketId = null,
    string? Protocol = null,
    string? FieldFilterName = null,
    string? FieldValue = null,
    string? TopicId = null,
    bool AllowLlm = false,
    int MaxCitations = 6,
    int MaxTraits = 8);

/// <summary>回答引用 DTO。</summary>
/// <param name="ArticleId">文章 ID。</param>
/// <param name="SectionId">小节 ID（可空）。</param>
/// <param name="Title">标题。</param>
/// <param name="Snippet">片段原文（已校验为小节正文子串）。</param>
public sealed record KnowledgeCitationDto(string ArticleId, string? SectionId, string Title, string Snippet);

/// <summary>包特性命中 DTO。</summary>
/// <param name="TraitId">特性 ID。</param>
/// <param name="Protocol">协议名。</param>
/// <param name="Category">类别名。</param>
/// <param name="Title">标题。</param>
/// <param name="Description">说明。</param>
/// <param name="Confidence">置信度（0–1）。</param>
/// <param name="EvidenceSummary">证据摘要。</param>
/// <param name="EvidenceKind">证据类别。</param>
/// <param name="EvidenceValue">证据值。</param>
public sealed record TraitMatchDto(
    string TraitId,
    string Protocol,
    string Category,
    string Title,
    string Description,
    double Confidence,
    string EvidenceSummary,
    string EvidenceKind,
    string EvidenceValue);

/// <summary>知识回答 DTO。</summary>
/// <param name="Mode">模式名（小写）。</param>
/// <param name="Answer">回答文本（含 [n] 引用标记）。</param>
/// <param name="Citations">已校验引用。</param>
/// <param name="Traits">特性命中列表。</param>
/// <param name="SuggestedTopicIds">建议主题。</param>
/// <param name="Gaps">未命中缺口。</param>
/// <param name="Confidence">置信度（0–1）。</param>
/// <param name="UsedLlm">是否经 LLM 润色。</param>
/// <param name="Source">来源：<c>offline</c> / <c>llm-polished</c> / <c>llm-fallback</c>。</param>
public sealed record KnowledgeAnswerDto(
    string Mode,
    string Answer,
    IReadOnlyList<KnowledgeCitationDto> Citations,
    IReadOnlyList<TraitMatchDto> Traits,
    IReadOnlyList<string> SuggestedTopicIds,
    IReadOnlyList<string> Gaps,
    double Confidence,
    bool UsedLlm,
    string Source);

/// <summary>学习路径步骤 DTO。</summary>
/// <param name="TopicId">主题 ID。</param>
/// <param name="Title">标题。</param>
/// <param name="Goal">目标。</param>
/// <param name="PrerequisiteTopicIds">前置主题。</param>
/// <param name="ExerciseHints">练习提示。</param>
public sealed record LearningStepDto(
    string TopicId,
    string Title,
    string Goal,
    IReadOnlyList<string> PrerequisiteTopicIds,
    IReadOnlyList<string> ExerciseHints);

/// <summary>学习路径 DTO。</summary>
/// <param name="Id">路径 ID。</param>
/// <param name="Title">标题。</param>
/// <param name="Protocol">协议（可空）。</param>
/// <param name="Description">说明。</param>
/// <param name="Level">级别。</param>
/// <param name="Steps">步骤。</param>
public sealed record LearningPathDto(
    string Id,
    string Title,
    string? Protocol,
    string Description,
    string Level,
    IReadOnlyList<LearningStepDto> Steps);
