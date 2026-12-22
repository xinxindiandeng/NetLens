namespace NetLens.Kernel.Models;

/// <summary>修改记录（v2.2 扩展为改包轨迹单元）。</summary>
/// <param name="RuleId">规则 ID。</param>
/// <param name="RuleName">规则名。</param>
/// <param name="Time">修改时间。</param>
/// <param name="Plane">改包平面。</param>
/// <param name="OriginalLength">原始长度。</param>
/// <param name="ModifiedLength">修改后长度。</param>
/// <param name="Summary">摘要。</param>
/// <param name="Before">修改前字节。</param>
/// <param name="After">修改后字节。</param>
/// <param name="PlanId">计划 ID（可空）。</param>
/// <param name="LineageId">轨迹 ID（可空）。</param>
/// <param name="Stage">所处阶段。</param>
/// <param name="ResultPacketId">结果包 ID（可空）。</param>
/// <param name="ResultExchangeId">结果会话 ID（可空）。</param>
/// <param name="RecapturedPacketId">回抓包 ID（可空）。</param>
/// <param name="RecaptureConfidence">回抓置信度（可空）。</param>
public sealed record MutationRecord(
    string RuleId,
    string RuleName,
    DateTimeOffset Time,
    MutationPlane Plane,
    int OriginalLength,
    int ModifiedLength,
    string Summary,
    ReadOnlyMemory<byte> Before,
    ReadOnlyMemory<byte> After,
    Guid? PlanId = null,
    Guid? LineageId = null,
    ModificationStage Stage = ModificationStage.Planned,
    long? ResultPacketId = null,
    long? ResultExchangeId = null,
    long? RecapturedPacketId = null,
    double? RecaptureConfidence = null);

/// <summary>改包持久化记录（轨迹库 <c>modification_record</c> 行）。</summary>
/// <param name="RecordId">记录 ID。</param>
/// <param name="LineageId">轨迹 ID。</param>
/// <param name="PlanId">计划 ID（可空）。</param>
/// <param name="RuleId">规则 ID（可空）。</param>
/// <param name="RuleName">规则名（可空）。</param>
/// <param name="Time">时间。</param>
/// <param name="Plane">改包平面。</param>
/// <param name="Stage">阶段。</param>
/// <param name="OriginalLength">原始长度。</param>
/// <param name="ModifiedLength">修改后长度。</param>
/// <param name="Summary">摘要。</param>
/// <param name="ResultPacketId">结果包 ID（可空）。</param>
/// <param name="ResultExchangeId">结果会话 ID（可空）。</param>
/// <param name="RecapturedPacketId">回抓包 ID（可空）。</param>
/// <param name="RecaptureConfidence">回抓置信度（可空）。</param>
public sealed record ModificationRecord(
    Guid RecordId,
    Guid LineageId,
    Guid? PlanId,
    string? RuleId,
    string? RuleName,
    DateTimeOffset Time,
    MutationPlane Plane,
    ModificationStage Stage,
    int OriginalLength,
    int ModifiedLength,
    string Summary,
    long? ResultPacketId = null,
    long? ResultExchangeId = null,
    long? RecapturedPacketId = null,
    double? RecaptureConfidence = null);

/// <summary>轨迹节点种类。</summary>
public enum LineageNodeKind
{
    /// <summary>原始包/请求。</summary>
    Original,

    /// <summary>改包结果。</summary>
    Modified,

    /// <summary>已放行。</summary>
    Released,

    /// <summary>已发送。</summary>
    Sent,

    /// <summary>已回抓。</summary>
    Recaptured,

    /// <summary>派生节点（对端响应/重传等）。</summary>
    Derived,

    /// <summary>已验证。</summary>
    Verified,

    /// <summary>失败。</summary>
    Failed,

    /// <summary>未回抓过期。</summary>
    Expired,
}

/// <summary>轨迹节点（时间线单元）。</summary>
/// <param name="Id">节点 ID。</param>
/// <param name="LineageId">轨迹 ID。</param>
/// <param name="Kind">节点种类。</param>
/// <param name="Stage">阶段。</param>
/// <param name="At">时间。</param>
/// <param name="PacketId">关联包 ID（可空）。</param>
/// <param name="ExchangeId">关联会话 ID（可空）。</param>
/// <param name="FlowId">关联流 ID（可空）。</param>
/// <param name="ParentNodeId">父节点 ID（可空）。</param>
/// <param name="Plane">改包平面。</param>
/// <param name="Channel">通道（可空）。</param>
/// <param name="Label">标签。</param>
/// <param name="Summary">摘要（可空）。</param>
/// <param name="PlanId">计划 ID（可空）。</param>
/// <param name="Attributes">附加属性（可空）。</param>
public sealed record LineageNode(
    long Id,
    Guid LineageId,
    LineageNodeKind Kind,
    ModificationStage Stage,
    DateTimeOffset At,
    long? PacketId,
    long? ExchangeId,
    long? FlowId,
    long? ParentNodeId,
    MutationPlane Plane,
    ModificationChannel? Channel,
    string Label,
    string? Summary = null,
    string? PlanId = null,
    IReadOnlyDictionary<string, string>? Attributes = null);

/// <summary>一次改包的全链路轨迹。</summary>
/// <param name="Id">轨迹 ID。</param>
/// <param name="SessionId">抓包会话 ID。</param>
/// <param name="Title">标题。</param>
/// <param name="RootPacketId">根包 ID（可空）。</param>
/// <param name="RootExchangeId">根会话 ID（可空）。</param>
/// <param name="State">当前阶段。</param>
/// <param name="Nodes">节点列表。</param>
/// <param name="Links">回抓边列表。</param>
/// <param name="Plan">改包计划（可空）。</param>
/// <param name="Modifications">修改记录列表。</param>
/// <param name="CreatedAt">创建时间。</param>
/// <param name="UpdatedAt">更新时间。</param>
public sealed record TrafficLineage(
    Guid Id,
    long SessionId,
    string Title,
    long? RootPacketId,
    long? RootExchangeId,
    ModificationStage State,
    IReadOnlyList<LineageNode> Nodes,
    IReadOnlyList<RecaptureLink> Links,
    ModificationPlan? Plan,
    IReadOnlyList<MutationRecord> Modifications,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    /// <summary>按指定字段生成副本（未提供字段保持原值）。</summary>
    public TrafficLineage With(
        ModificationStage? state = null,
        IReadOnlyList<LineageNode>? nodes = null,
        IReadOnlyList<RecaptureLink>? links = null,
        ModificationPlan? plan = null,
        IReadOnlyList<MutationRecord>? modifications = null,
        DateTimeOffset? updatedAt = null) =>
        this with
        {
            State = state ?? State,
            Nodes = nodes ?? Nodes,
            Links = links ?? Links,
            Plan = plan ?? Plan,
            Modifications = modifications ?? Modifications,
            UpdatedAt = updatedAt ?? UpdatedAt,
        };
}

/// <summary>轨迹查询条件。</summary>
/// <param name="SessionId">会话 ID（可空）。</param>
/// <param name="LineageId">轨迹 ID（可空）。</param>
/// <param name="PacketId">包 ID（可空）。</param>
/// <param name="ExchangeId">会话 ID（可空）。</param>
/// <param name="State">阶段（可空）。</param>
/// <param name="Plane">改包平面（可空）。</param>
/// <param name="From">起始时间（可空）。</param>
/// <param name="To">截止时间（可空）。</param>
/// <param name="Limit">最大条数（默认 100）。</param>
public sealed record LineageQuery(
    long? SessionId = null,
    Guid? LineageId = null,
    long? PacketId = null,
    long? ExchangeId = null,
    ModificationStage? State = null,
    MutationPlane? Plane = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    int Limit = 100);

/// <summary>轨迹增量事件（UI 实时刷新）。</summary>
/// <param name="LineageId">轨迹 ID。</param>
/// <param name="Node">新增/更新节点（可空）。</param>
/// <param name="Link">新增/更新回抓边（可空）。</param>
/// <param name="State">当前阶段。</param>
/// <param name="At">时间。</param>
public sealed record LineageUpdate(
    Guid LineageId,
    LineageNode? Node,
    RecaptureLink? Link,
    ModificationStage State,
    DateTimeOffset At);
