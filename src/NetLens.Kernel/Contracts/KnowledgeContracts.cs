namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>包特性类别（§14.4）。</summary>
public enum TraitCategory
{
    /// <summary>握手。</summary>
    Handshake,

    /// <summary>连接管理。</summary>
    Connection,

    /// <summary>状态。</summary>
    State,

    /// <summary>路由 / 寻址。</summary>
    Routing,

    /// <summary>安全。</summary>
    Security,

    /// <summary>异常。</summary>
    Anomaly,

    /// <summary>性能。</summary>
    Performance,

    /// <summary>应用层。</summary>
    Application,
}

/// <summary>知识助手模式（§14.4）。</summary>
public enum KnowledgeQueryMode
{
    /// <summary>包特性。</summary>
    Traits,

    /// <summary>知识检索。</summary>
    Search,

    /// <summary>问一问。</summary>
    Ask,

    /// <summary>字段帮助。</summary>
    FieldHelp,

    /// <summary>学习路径。</summary>
    LearningPath,
}

/// <summary>回答来源（离线优先；LLM 仅润色）。</summary>
public enum KnowledgeAnswerSource
{
    /// <summary>离线模板组装。</summary>
    Offline,

    /// <summary>LLM 润色通过引用校验。</summary>
    LlmPolished,

    /// <summary>LLM 失败 / 校验不通过，回退离线。</summary>
    LlmFallback,
}

/// <summary>证据引用（字段 / 专家信息 / 载荷特征）。</summary>
public sealed record KnowledgeEvidenceRef(string Kind, string Value);

/// <summary>包特性条目（“这个包具备什么特性”）。</summary>
public sealed record PacketTrait(
    string Id,
    ProtocolId Protocol,
    TraitCategory Category,
    string Title,
    string Description,
    IReadOnlyList<string> Tags,
    string? TopicId = null,
    string? Reference = null);

/// <summary>当前包命中某特性（带证据）。</summary>
public sealed record TraitMatch(
    PacketTrait Trait,
    double Confidence,
    string EvidenceSummary,
    KnowledgeEvidenceRef Evidence);

/// <summary>知识文章小节。</summary>
public sealed record KnowledgeSection(
    string Id,
    string Heading,
    string Body,
    int Order,
    string? Reference = null);

/// <summary>知识文章（协议 / 字段 / 常见包 / 故障）。</summary>
public sealed record KnowledgeArticle(
    string Id,
    string Title,
    string? Protocol,
    string Category,
    IReadOnlyList<KnowledgeSection> Sections,
    IReadOnlyList<string> Tags,
    string? RfcNumber = null,
    IReadOnlyList<string>? RelatedTopicIds = null,
    string Source = "builtin",
    string Version = "1.0.0",
    DateTimeOffset UpdatedAt = default);

/// <summary>知识库检索查询。</summary>
public sealed record KnowledgeQuery(
    string? Text = null,
    ProtocolId? Protocol = null,
    IReadOnlyList<string>? Tags = null,
    string? Category = null,
    int MaxResults = 8,
    bool IncludeSections = true);

/// <summary>回答引用（可校验、可跳转）。</summary>
public sealed record KnowledgeCitation(
    string ArticleId,
    string? SectionId,
    string Title,
    string Snippet);

/// <summary>知识助手统一请求。</summary>
public sealed record PacketKnowledgeQuery(
    KnowledgeQueryMode Mode,
    string? Question = null,
    long? PacketId = null,
    ProtocolId? Protocol = null,
    string? FieldFilterName = null,
    string? FieldValue = null,
    string? TopicId = null,
    bool AllowLlm = false,
    int MaxCitations = 6,
    int MaxTraits = 8);

/// <summary>知识助手回答（离线可用；引用必可核对）。</summary>
public sealed record KnowledgeAnswer(
    KnowledgeQueryMode Mode,
    string Answer,
    IReadOnlyList<KnowledgeCitation> Citations,
    IReadOnlyList<TraitMatch> Traits,
    IReadOnlyList<string> SuggestedTopicIds,
    IReadOnlyList<string> Gaps,
    double Confidence,
    bool UsedLlm,
    KnowledgeAnswerSource Source);

/// <summary>学习路径步骤。</summary>
public sealed record LearningStep(
    string TopicId,
    string Title,
    string Goal,
    IReadOnlyList<string> PrerequisiteTopicIds,
    IReadOnlyList<string> ExerciseHints);

/// <summary>成体系学习路径（协议入门 → 字段 → 常见包 → 练习）。</summary>
public sealed record LearningPath(
    string Id,
    string Title,
    string? Protocol,
    string Description,
    IReadOnlyList<LearningStep> Steps,
    string Level);

/// <summary>知识缺口聚合（未命中的问题归一化后计数）。</summary>
public sealed record KnowledgeGapSummary(
    string NormalizedQuestion,
    int Count,
    DateTimeOffset LastAt);

/// <summary>特性目录与实例提取（模块内确定性算法）。</summary>
public interface IPackTraitCatalog
{
    /// <summary>全部内置特性。</summary>
    IReadOnlyList<PacketTrait> All { get; }

    /// <summary>按包 ID 匹配特性（需注入会话存储；未命中返回空列表）。</summary>
    ValueTask<IReadOnlyList<TraitMatch>> MatchAsync(long packetId, CancellationToken ct = default);

    /// <summary>按包记录匹配特性（可选解析结果与 HTTP 事务上下文）。</summary>
    ValueTask<IReadOnlyList<TraitMatch>> MatchAsync(
        PacketRecord packet,
        DissectedPacket? dissection,
        Exchange? exchange,
        CancellationToken ct = default);
}

/// <summary>知识库检索 / 文章 / 学习路径（内置离线数据 + 插件知识包合并）。</summary>
public interface IPackKnowledgeBase
{
    /// <summary>当前可检索文章总数（内置 + 插件）。</summary>
    int ArticleCount { get; }

    /// <summary>检索文章（按关键词 / 协议 / 标签 / 类别打分排序）。</summary>
    ValueTask<IReadOnlyList<KnowledgeArticle>> SearchAsync(KnowledgeQuery query, CancellationToken ct = default);

    /// <summary>按标识取文章。</summary>
    ValueTask<KnowledgeArticle?> GetArticleAsync(string articleId, CancellationToken ct = default);

    /// <summary>学习路径列表（按协议过滤，空表示全部）。</summary>
    ValueTask<IReadOnlyList<LearningPath>> GetLearningPathsAsync(string? protocol, CancellationToken ct = default);

    /// <summary>注册（或替换同 Id）插件知识包。</summary>
    ValueTask RegisterProviderAsync(IKnowledgeProvider provider, CancellationToken ct = default);

    /// <summary>注销插件知识包；成功返回 <c>true</c>。</summary>
    ValueTask<bool> UnregisterProviderAsync(string providerId, CancellationToken ct = default);
}

/// <summary>知识包提供者扩展点（插件 / 声明式知识包实现）。</summary>
public interface IKnowledgeProvider
{
    /// <summary>提供者标识。</summary>
    string Id { get; }

    /// <summary>显示名。</summary>
    string DisplayName { get; }

    /// <summary>版本。</summary>
    string Version { get; }

    /// <summary>提供文章。</summary>
    ValueTask<IReadOnlyList<KnowledgeArticle>> GetArticlesAsync(CancellationToken ct = default);

    /// <summary>提供包特性。</summary>
    ValueTask<IReadOnlyList<PacketTrait>> GetTraitsAsync(CancellationToken ct = default);

    /// <summary>提供学习路径。</summary>
    ValueTask<IReadOnlyList<LearningPath>> GetLearningPathsAsync(CancellationToken ct = default);
}
