namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>回抓目标类型（要抓回什么）。</summary>
public enum RecaptureTarget
{
    /// <summary>改包本身再次被观测。</summary>
    ModifiedPacket,

    /// <summary>改包后对端响应/新会话。</summary>
    PeerResponse,

    /// <summary>代理平面产生/重放的会话。</summary>
    ProxyExchange,

    /// <summary>改包重传。</summary>
    Retransmission,
}

/// <summary>回抓匹配策略。</summary>
public enum RecaptureMatchPolicy
{
    /// <summary>定长替换：指纹 + 流 + 窗。</summary>
    StrictFingerprint,

    /// <summary>变长/加密面：流 + 方向 + 时间 + 长度容差。</summary>
    FlowAndWindow,

    /// <summary>相关性令牌优先。</summary>
    TokenFirst,

    /// <summary>发送器自发自抓。</summary>
    SenderEcho,
}

/// <summary>回抓期望（执行成功即登记，匹配后解除）。</summary>
/// <param name="Id">期望 ID。</param>
/// <param name="LineageId">轨迹 ID。</param>
/// <param name="SessionId">抓包会话 ID。</param>
/// <param name="Plane">改包平面。</param>
/// <param name="Channel">执行通道。</param>
/// <param name="Target">回抓目标。</param>
/// <param name="OriginPacketId">原始包 ID（可空）。</param>
/// <param name="OriginExchangeId">原始会话 ID（可空）。</param>
/// <param name="ExpectedFlowKey">期望流键（可空）。</param>
/// <param name="ExpectedDirection">期望方向（可空）。</param>
/// <param name="ExpectedFingerprint">改后指纹（可空）。</param>
/// <param name="OriginalFingerprint">改前指纹（可空）。</param>
/// <param name="ExpectedLength">期望长度。</param>
/// <param name="LengthTolerance">长度相对容差。</param>
/// <param name="NotBefore">生效起点。</param>
/// <param name="ExpiresAt">过期时间。</param>
/// <param name="Policy">匹配策略。</param>
/// <param name="CorrelationToken">相关性令牌（可空）。</param>
/// <param name="MinConfidence">最低置信度。</param>
/// <param name="MaxMatches">最大命中次数。</param>
public sealed record RecaptureExpectation(
    Guid Id,
    Guid LineageId,
    long SessionId,
    MutationPlane Plane,
    ModificationChannel Channel,
    RecaptureTarget Target,
    long? OriginPacketId,
    long? OriginExchangeId,
    FlowKey? ExpectedFlowKey,
    PacketDirection? ExpectedDirection,
    PayloadFingerprint? ExpectedFingerprint,
    PayloadFingerprint? OriginalFingerprint,
    int ExpectedLength,
    double LengthTolerance,
    DateTimeOffset NotBefore,
    DateTimeOffset ExpiresAt,
    RecaptureMatchPolicy Policy,
    string? CorrelationToken,
    double MinConfidence,
    int MaxMatches)
{
    /// <summary>判断在指定时刻是否仍生效。</summary>
    /// <param name="now">当前时间。</param>
    public bool IsActive(DateTimeOffset now) => now >= NotBefore && now < ExpiresAt;
}

/// <summary>回抓候选（由已处理包/会话构造）。</summary>
/// <param name="PacketId">包 ID（可空）。</param>
/// <param name="ExchangeId">会话 ID（可空）。</param>
/// <param name="FlowId">流 ID（可空）。</param>
/// <param name="FlowKey">流键（可空）。</param>
/// <param name="Direction">方向。</param>
/// <param name="At">观测时间。</param>
/// <param name="TotalLength">总长度。</param>
/// <param name="Fingerprint">内容指纹。</param>
/// <param name="CorrelationToken">相关性令牌（可空）。</param>
/// <param name="Protocol">协议名（可空）。</param>
/// <param name="Summary">摘要（可空）。</param>
/// <param name="TcpSeq">TCP 序号（可空）。</param>
public sealed record RecaptureCandidate(
    long? PacketId,
    long? ExchangeId,
    long? FlowId,
    FlowKey? FlowKey,
    PacketDirection Direction,
    DateTimeOffset At,
    int TotalLength,
    PayloadFingerprint Fingerprint,
    string? CorrelationToken = null,
    string? Protocol = null,
    string? Summary = null,
    uint? TcpSeq = null);

/// <summary>回抓匹配信号种类。</summary>
public enum RecaptureSignalKind
{
    /// <summary>相关性令牌。</summary>
    Token,

    /// <summary>传输层序号。</summary>
    TransportSeq,

    /// <summary>内容指纹。</summary>
    Fingerprint,

    /// <summary>流匹配。</summary>
    FlowMatch,

    /// <summary>方向匹配。</summary>
    DirectionMatch,

    /// <summary>长度匹配。</summary>
    LengthMatch,

    /// <summary>时间接近度。</summary>
    TimeProximity,

    /// <summary>会话连续性。</summary>
    ExchangeContinuity,
}

/// <summary>单个匹配信号。</summary>
/// <param name="Kind">信号种类。</param>
/// <param name="Score">得分（0~1）。</param>
/// <param name="Weight">权重。</param>
/// <param name="Detail">说明。</param>
public sealed record RecaptureSignal(
    RecaptureSignalKind Kind,
    double Score,
    double Weight,
    string Detail);

/// <summary>回抓目标引用。</summary>
/// <param name="Kind">目标类型。</param>
/// <param name="PacketId">包 ID（可空）。</param>
/// <param name="ExchangeId">会话 ID（可空）。</param>
/// <param name="FlowId">流 ID（可空）。</param>
public readonly record struct ReCapturedRef(
    RecaptureTarget Kind,
    long? PacketId,
    long? ExchangeId,
    long? FlowId);

/// <summary>回抓匹配结论。</summary>
/// <param name="ExpectationId">期望 ID。</param>
/// <param name="Target">回抓目标引用。</param>
/// <param name="Confidence">置信度（0~1）。</param>
/// <param name="IsAmbiguous">是否歧义（Top1 与 Top2 接近）。</param>
/// <param name="Signals">信号列表。</param>
/// <param name="Latency">从期望生效到命中的延迟。</param>
public sealed record RecaptureMatch(
    Guid ExpectationId,
    ReCapturedRef Target,
    double Confidence,
    bool IsAmbiguous,
    IReadOnlyList<RecaptureSignal> Signals,
    TimeSpan Latency);

/// <summary>轨迹中的回抓关联边。</summary>
/// <param name="Id">边 ID。</param>
/// <param name="LineageId">轨迹 ID。</param>
/// <param name="OriginPacketId">原始包 ID（可空）。</param>
/// <param name="OriginExchangeId">原始会话 ID（可空）。</param>
/// <param name="ReCaptured">回抓目标引用。</param>
/// <param name="Confidence">置信度。</param>
/// <param name="IsAmbiguous">是否歧义。</param>
/// <param name="Signals">信号列表。</param>
/// <param name="Latency">延迟。</param>
/// <param name="IsVerified">是否已验证。</param>
/// <param name="At">记录时间。</param>
public sealed record RecaptureLink(
    long Id,
    Guid LineageId,
    long? OriginPacketId,
    long? OriginExchangeId,
    ReCapturedRef ReCaptured,
    double Confidence,
    bool IsAmbiguous,
    IReadOnlyList<RecaptureSignal> Signals,
    TimeSpan Latency,
    bool IsVerified,
    DateTimeOffset At);

/// <summary>改包效果判定。</summary>
public enum RecaptureVerdict
{
    /// <summary>按预期生效。</summary>
    AppliedAsIntended,

    /// <summary>部分生效。</summary>
    PartiallyApplied,

    /// <summary>被对端拒绝。</summary>
    RejectedByPeer,

    /// <summary>无响应/未回抓。</summary>
    NoResponse,

    /// <summary>回抓结果与改包无关。</summary>
    Unrelated,
}

/// <summary>回抓验证结果（预期 vs 回抓）。</summary>
/// <param name="LineageId">轨迹 ID。</param>
/// <param name="Verdict">判定。</param>
/// <param name="ByteSimilarity">字节相似度（0~1）。</param>
/// <param name="ActualChanges">实际字段变化。</param>
/// <param name="EvidenceIds">证据 ID 列表。</param>
/// <param name="Summary">摘要。</param>
/// <param name="At">时间。</param>
/// <param name="Insights">改包影响分析产出的洞察（可空；v3.72 加性）。</param>
public sealed record RecaptureVerification(
    Guid LineageId,
    RecaptureVerdict Verdict,
    double ByteSimilarity,
    IReadOnlyList<FieldChange> ActualChanges,
    IReadOnlyList<string> EvidenceIds,
    string Summary,
    DateTimeOffset At,
    IReadOnlyList<AnalysisInsight>? Insights = null);

/// <summary>回抓期望登记计数快照。</summary>
/// <param name="Active">当前活跃期望数。</param>
/// <param name="TotalArmed">累计登记数。</param>
/// <param name="TotalMatched">累计命中数。</param>
/// <param name="TotalExpired">累计过期数。</param>
/// <param name="TotalRejected">累计拒绝登记数。</param>
/// <param name="TotalAmbiguous">累计歧义数。</param>
public sealed record RecaptureWatchMetrics(
    int Active,
    int TotalArmed,
    int TotalMatched,
    int TotalExpired,
    int TotalRejected,
    int TotalAmbiguous);
