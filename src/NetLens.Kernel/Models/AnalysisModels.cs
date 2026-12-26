namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>分析范围种类（§12）。</summary>
public enum AnalysisScopeKind
{
    /// <summary>单包。</summary>
    Packet,

    /// <summary>选中包集合。</summary>
    SelectedPackets,

    /// <summary>单个 HTTP 事务。</summary>
    Exchange,

    /// <summary>单条流。</summary>
    Flow,

    /// <summary>多条流。</summary>
    FlowSet,

    /// <summary>过滤结果。</summary>
    FilterResult,

    /// <summary>时间范围。</summary>
    TimeRange,

    /// <summary>整个会话。</summary>
    Session,
}

/// <summary>分析目标类型（§12）。</summary>
public enum AnalysisKind
{
    /// <summary>综合体检。</summary>
    General,

    /// <summary>异常检测。</summary>
    Anomaly,

    /// <summary>根因假设。</summary>
    RootCause,

    /// <summary>安全 / 暴露。</summary>
    Security,

    /// <summary>时延 / 吞吐 / 重传。</summary>
    Performance,

    /// <summary>协议错误。</summary>
    ProtocolError,

    /// <summary>字段解释。</summary>
    FieldExplain,

    /// <summary>改包草案（仅出草案）。</summary>
    ModificationDraft,

    /// <summary>改包影响。</summary>
    ModificationImpact,

    /// <summary>会话总结。</summary>
    SessionSummary,
}

/// <summary>归一后的分析范围（§3.5.2）。</summary>
/// <param name="Kind">范围种类。</param>
/// <param name="SessionId">会话 Id（可空）。</param>
/// <param name="PacketIds">包 Id 列表（可空）。</param>
/// <param name="ExchangeIds">事务 Id 列表（可空）。</param>
/// <param name="FlowIds">流 Id 列表（可空）。</param>
/// <param name="FilterExpression">过滤表达式（可空）。</param>
/// <param name="From">时间范围起点（可空）。</param>
/// <param name="To">时间范围终点（可空）。</param>
/// <param name="MaxItems">最多输入条目数（默认 50）。</param>
public sealed record AnalysisScope(
    AnalysisScopeKind Kind,
    long? SessionId = null,
    IReadOnlyList<long>? PacketIds = null,
    IReadOnlyList<long>? ExchangeIds = null,
    IReadOnlyList<long>? FlowIds = null,
    string? FilterExpression = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    int MaxItems = 50);

/// <summary>一次分析请求（§3.5.2）。</summary>
/// <param name="Kind">分析目标类型。</param>
/// <param name="Scope">分析范围。</param>
/// <param name="PlaybookId">指定剧本 Id（可空，由引擎自动选择）。</param>
/// <param name="OfflineOnly">只走离线分析，不调用 LLM。</param>
/// <param name="IncludePayload">是否允许携带脱敏后的载荷预览。</param>
/// <param name="MaxInsights">最大洞察条数（默认 12）。</param>
/// <param name="Run">AI 运行选项（可空）。</param>
/// <param name="TimeBudget">本次分析时间预算（可空，用服务默认）。</param>
/// <param name="FocusField">字段解释聚焦的字段名（可空）。</param>
public sealed record AnalysisRequest(
    AnalysisKind Kind,
    AnalysisScope Scope,
    string? PlaybookId = null,
    bool OfflineOnly = false,
    bool IncludePayload = false,
    int MaxInsights = 12,
    AiRunOptions? Run = null,
    TimeSpan? TimeBudget = null,
    string? FocusField = null);

/// <summary>单个参与分析的实体摘要（不含完整载荷）。</summary>
/// <param name="PacketId">包 Id（可空）。</param>
/// <param name="FlowId">流 Id（可空）。</param>
/// <param name="ExchangeId">事务 Id（可空）。</param>
/// <param name="TopProtocol">顶层协议。</param>
/// <param name="Summary">摘要文本（已脱敏）。</param>
/// <param name="Length">长度（字节）。</param>
/// <param name="Experts">相关专家提示。</param>
/// <param name="Classification">分类结果（可空）。</param>
/// <param name="Metrics">流指标（可空）。</param>
/// <param name="PayloadPreview">脱敏后的载荷预览（可空）。</param>
/// <param name="Modifications">相关改包记录（可空）。</param>
public sealed record AnalysisInput(
    long? PacketId = null,
    long? FlowId = null,
    long? ExchangeId = null,
    ProtocolId TopProtocol = ProtocolId.Unknown,
    string Summary = "",
    int Length = 0,
    IReadOnlyList<ExpertInfo>? Experts = null,
    ClassificationResult? Classification = null,
    FlowMetrics? Metrics = null,
    string? PayloadPreview = null,
    IReadOnlyList<MutationRecord>? Modifications = null);

/// <summary>证据来源类型。</summary>
public enum EvidenceKind
{
    /// <summary>数据包。</summary>
    Packet,

    /// <summary>协议字段。</summary>
    Field,

    /// <summary>专家提示。</summary>
    Expert,

    /// <summary>流。</summary>
    Flow,

    /// <summary>HTTP 事务。</summary>
    Exchange,

    /// <summary>统计。</summary>
    Statistic,

    /// <summary>基线。</summary>
    Baseline,

    /// <summary>改包记录。</summary>
    Modification,

    /// <summary>回抓结果。</summary>
    Recapture,

    /// <summary>差异。</summary>
    Diff,

    /// <summary>其它洞察。</summary>
    Insight,
}

/// <summary>洞察 / 建议引用的证据（§3.5.2）：UI 可跳转、校验可核对。</summary>
/// <param name="Id">证据 Id（如 <c>E1</c>，由 <see cref="Contracts.EvidenceCatalog"/> 分配）。</param>
/// <param name="Kind">证据类型。</param>
/// <param name="PacketId">包 Id（可空）。</param>
/// <param name="FlowId">流 Id（可空）。</param>
/// <param name="ExchangeId">事务 Id（可空）。</param>
/// <param name="LineageId">轨迹 Id（可空）。</param>
/// <param name="FilterName">字段名（可空）。</param>
/// <param name="Offset">字节偏移（可空）。</param>
/// <param name="Length">字节长度（可空）。</param>
/// <param name="Summary">证据摘要（脱敏）。</param>
/// <param name="Value">字段值（脱敏，可空）。</param>
/// <param name="DisplayValue">显示值（可空）。</param>
/// <param name="Weight">权重（默认 1.0）。</param>
public sealed record EvidenceRef(
    string Id,
    EvidenceKind Kind,
    long? PacketId = null,
    long? FlowId = null,
    long? ExchangeId = null,
    Guid? LineageId = null,
    string? FilterName = null,
    int? Offset = null,
    int? Length = null,
    string Summary = "",
    string? Value = null,
    string? DisplayValue = null,
    double Weight = 1.0)
{
    /// <summary>证据是否指向给定范围内的实体。</summary>
    /// <param name="scope">分析范围。</param>
    public bool PointsTo(AnalysisScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (PacketId is { } packet && scope.PacketIds is { Count: > 0 } && !scope.PacketIds.Contains(packet))
        {
            return false;
        }

        if (FlowId is { } flow && scope.FlowIds is { Count: > 0 } && !scope.FlowIds.Contains(flow))
        {
            return false;
        }

        if (ExchangeId is { } exchange && scope.ExchangeIds is { Count: > 0 } && !scope.ExchangeIds.Contains(exchange))
        {
            return false;
        }

        return true;
    }
}

/// <summary>洞察严重度。</summary>
public enum InsightSeverity
{
    /// <summary>信息。</summary>
    Info,

    /// <summary>低。</summary>
    Low,

    /// <summary>中。</summary>
    Medium,

    /// <summary>高。</summary>
    High,

    /// <summary>严重。</summary>
    Critical,
}

/// <summary>洞察用户处置状态。</summary>
public enum AnalysisInsightState
{
    /// <summary>未处置。</summary>
    Open,

    /// <summary>已采纳。</summary>
    Accepted,

    /// <summary>已拒绝。</summary>
    Rejected,

    /// <summary>已忽略。</summary>
    Dismissed,
}

/// <summary>洞察产出引擎。</summary>
public enum AnalysisRunKind
{
    /// <summary>纯启发式。</summary>
    Heuristic,

    /// <summary>仅离线分析器。</summary>
    AnalyzerOnly,

    /// <summary>仅 LLM。</summary>
    Llm,

    /// <summary>分析器 + LLM 混合。</summary>
    Hybrid,

    /// <summary>离线回退。</summary>
    OfflineFallback,
}

/// <summary>用户反馈类型。</summary>
public enum AnalysisFeedback
{
    /// <summary>采纳。</summary>
    Accepted,

    /// <summary>拒绝。</summary>
    Rejected,

    /// <summary>忽略。</summary>
    Dismissed,

    /// <summary>误报。</summary>
    FalsePositive,

    /// <summary>有用。</summary>
    Helpful,
}

/// <summary>单条洞察（分析产出的最小单元，§3.5.2）。</summary>
/// <param name="Id">洞察 Id（Guid 字符串）。</param>
/// <param name="Kind">分析类型。</param>
/// <param name="Severity">严重度。</param>
/// <param name="Title">标题。</param>
/// <param name="Summary">摘要。</param>
/// <param name="RootCause">根因假设（可空）。</param>
/// <param name="SuggestedFix">建议修复（可空）。</param>
/// <param name="Evidence">引用证据（至少 1 条）。</param>
/// <param name="Confidence">置信度（0~1）。</param>
/// <param name="Tags">标签。</param>
/// <param name="PlaybookId">剧本 Id（可空）。</param>
/// <param name="Engine">产出引擎。</param>
/// <param name="ModelId">模型标识（可空）。</param>
/// <param name="At">产出时间。</param>
/// <param name="State">用户处置状态。</param>
/// <param name="UserNote">用户备注（可空）。</param>
public sealed record AnalysisInsight(
    string Id,
    AnalysisKind Kind,
    InsightSeverity Severity,
    string Title,
    string Summary,
    string? RootCause,
    string? SuggestedFix,
    IReadOnlyList<EvidenceRef> Evidence,
    double Confidence,
    IReadOnlyList<string> Tags,
    string? PlaybookId,
    AnalysisRunKind Engine,
    string? ModelId,
    DateTimeOffset At,
    AnalysisInsightState State = AnalysisInsightState.Open,
    string? UserNote = null);

/// <summary>分析运行统计。</summary>
/// <param name="InputPackets">输入包数。</param>
/// <param name="InputFlows">输入流数。</param>
/// <param name="InputExchanges">输入事务数。</param>
/// <param name="AnalyzerInsights">分析器产出条数。</param>
/// <param name="LlmInsights">LLM 产出条数。</param>
/// <param name="DroppedByVerifier">被证据校验剔除条数。</param>
/// <param name="CacheHits">缓存命中次数。</param>
/// <param name="PromptTokens">Prompt token 数。</param>
/// <param name="CompletionTokens">补全 token 数。</param>
/// <param name="ElapsedMs">总耗时（毫秒）。</param>
/// <param name="UsedLlm">是否使用了 LLM。</param>
/// <param name="Degraded">是否发生降级。</param>
public sealed record AnalysisStats(
    int InputPackets = 0,
    int InputFlows = 0,
    int InputExchanges = 0,
    int AnalyzerInsights = 0,
    int LlmInsights = 0,
    int DroppedByVerifier = 0,
    int CacheHits = 0,
    int PromptTokens = 0,
    int CompletionTokens = 0,
    long ElapsedMs = 0,
    bool UsedLlm = false,
    bool Degraded = false);

/// <summary>分析报告（服务 / 用例返回的领域结果）。</summary>
/// <param name="Id">报告 Id。</param>
/// <param name="SessionId">会话 Id（可空）。</param>
/// <param name="Request">原始请求。</param>
/// <param name="Insights">洞察列表。</param>
/// <param name="Warnings">警告列表。</param>
/// <param name="Engine">产出引擎。</param>
/// <param name="Stats">运行统计。</param>
/// <param name="At">生成时间。</param>
public sealed record AnalysisReport(
    long Id,
    long? SessionId,
    AnalysisRequest Request,
    IReadOnlyList<AnalysisInsight> Insights,
    IReadOnlyList<string> Warnings,
    AnalysisRunKind Engine,
    AnalysisStats Stats,
    DateTimeOffset At);

/// <summary>分析进度回调载荷。</summary>
/// <param name="Stage">阶段名。</param>
/// <param name="Percent">百分比（0~100）。</param>
/// <param name="InsightsSoFar">已产出洞察数。</param>
public sealed record AnalysisProgress(
    string Stage,
    int Percent,
    int InsightsSoFar = 0);

/// <summary>流式分析事件类型。</summary>
public enum AnalysisStreamEventKind
{
    /// <summary>进度。</summary>
    Progress,

    /// <summary>离线分析器洞察。</summary>
    AnalyzerInsight,

    /// <summary>LLM 综合增量。</summary>
    SynthesisDelta,

    /// <summary>最终洞察。</summary>
    Insight,

    /// <summary>证据校验结果。</summary>
    Verification,

    /// <summary>警告。</summary>
    Warning,

    /// <summary>结束。</summary>
    Done,

    /// <summary>错误。</summary>
    Error,
}

/// <summary>流式分析事件。</summary>
/// <param name="Kind">事件类型。</param>
/// <param name="Insight">洞察（可空）。</param>
/// <param name="Text">文本（可空）。</param>
/// <param name="Progress">进度（可空）。</param>
/// <param name="Warning">警告文本（可空）。</param>
/// <param name="Error">错误信息（可空）。</param>
public sealed record AnalysisStreamEvent(
    AnalysisStreamEventKind Kind,
    AnalysisInsight? Insight = null,
    string? Text = null,
    AnalysisProgress? Progress = null,
    string? Warning = null,
    ErrorInfo? Error = null);
