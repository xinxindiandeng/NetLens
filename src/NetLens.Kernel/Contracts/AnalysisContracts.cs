namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>离线分析器元数据（§3.5.4 / §12）。</summary>
/// <param name="Id">分析器 Id。</param>
/// <param name="Order">执行顺序（小值先）。</param>
/// <param name="Kinds">适用的分析类型。</param>
/// <param name="Protocols">限定协议集合（可空表示不限）。</param>
/// <param name="DisplayName">显示名。</param>
/// <param name="RequiresPayload">是否需要载荷预览。</param>
public sealed record InsightAnalyzerMetadata(
    string Id,
    int Order,
    IReadOnlyList<AnalysisKind> Kinds,
    IReadOnlySet<ProtocolId>? Protocols,
    string DisplayName,
    bool RequiresPayload = false);

/// <summary>离线分析器扩展点（§3.5.4）：只读、纯分析，不调用 LLM、不改包。</summary>
public interface IInsightAnalyzer
{
    /// <summary>分析器 Id。</summary>
    string Id { get; }

    /// <summary>分析器元数据。</summary>
    InsightAnalyzerMetadata Metadata { get; }

    /// <summary>分析一次输入并返回洞察（无发现返回空列表）。</summary>
    /// <param name="ctx">分析上下文。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<IReadOnlyList<AnalysisInsight>> AnalyzeAsync(AnalysisContext ctx, CancellationToken ct);
}

/// <summary>分析器输入上下文（§3.5.4）。</summary>
public sealed record AnalysisContext
{
    /// <summary>原始分析请求。</summary>
    public required AnalysisRequest Request { get; init; }

    /// <summary>会话 Id（可空）。</summary>
    public long? SessionId { get; init; }

    /// <summary>输入条目摘要。</summary>
    public IReadOnlyList<AnalysisInput> Inputs { get; init; } = [];

    /// <summary>全部专家提示。</summary>
    public IReadOnlyList<ExpertInfo> Experts { get; init; } = [];

    /// <summary>输入包 Id。</summary>
    public IReadOnlyList<long> InputPacketIds { get; init; } = [];

    /// <summary>输入流 Id。</summary>
    public IReadOnlyList<long> InputFlowIds { get; init; } = [];

    /// <summary>输入事务 Id。</summary>
    public IReadOnlyList<long> InputExchangeIds { get; init; } = [];

    /// <summary>证据目录（唯一可被洞察引用的证据集合）。</summary>
    public EvidenceCatalog Catalog { get; init; } = new();

    /// <summary>宿主可提供的服务（可空）。</summary>
    public IServiceProvider? Services { get; init; }

    /// <summary>本次分析追踪 Id。</summary>
    public Guid TraceId { get; init; }
}

/// <summary>证据目录（§3.5.4）：ID ↔ 证据对象，防幻觉校验基准。</summary>
public sealed class EvidenceCatalog
{
    private readonly List<EvidenceRef> _all = [];
    private readonly Dictionary<string, EvidenceRef> _byId = new(StringComparer.Ordinal);

    /// <summary>已登记证据（按登记顺序快照）。</summary>
    public IReadOnlyList<EvidenceRef> All => [.. _all];

    /// <summary>已登记数量。</summary>
    public int Count => _all.Count;

    /// <summary>登记一条证据并分配 <c>E1..En</c> 编号（若 <see cref="EvidenceRef.Id"/> 已存在则沿用）。</summary>
    /// <param name="evidence">证据。</param>
    public string Add(EvidenceRef evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        var id = string.IsNullOrWhiteSpace(evidence.Id) ? $"E{_all.Count + 1}" : evidence.Id.Trim();
        if (_byId.ContainsKey(id))
        {
            return id;
        }

        var normalized = evidence with { Id = id };
        _all.Add(normalized);
        _byId[id] = normalized;
        return id;
    }

    /// <summary>按 Id 取证据。</summary>
    /// <param name="id">证据 Id。</param>
    /// <param name="evidence">取到的证据。</param>
    public bool TryGet(string id, out EvidenceRef evidence)
    {
        if (!string.IsNullOrWhiteSpace(id) && _byId.TryGetValue(id.Trim(), out var found))
        {
            evidence = found;
            return true;
        }

        evidence = null!;
        return false;
    }

    /// <summary>目录内是否存在指定包的指定字段证据。</summary>
    /// <param name="packetId">包 Id。</param>
    /// <param name="filterName">字段过滤名。</param>
    public bool ContainsField(long packetId, string filterName) =>
        _all.Any(item => item.PacketId == packetId && string.Equals(item.FilterName, filterName, StringComparison.Ordinal));

    /// <summary>快照（Id → 证据）。</summary>
    public IReadOnlyDictionary<string, EvidenceRef> Snapshot() => new Dictionary<string, EvidenceRef>(_byId, StringComparer.Ordinal);
}

/// <summary>包分析引擎契约（§3.5.4）：实现归属模块 Ai（当前尚未落地，服务层可空注入）。</summary>
public interface IInsightEngine
{
    /// <summary>执行一次分析并返回报告。</summary>
    /// <param name="request">分析请求。</param>
    /// <param name="progress">进度回调（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<AnalysisReport> AnalyzeAsync(AnalysisRequest request, IProgress<AnalysisProgress>? progress, CancellationToken ct);

    /// <summary>流式分析。</summary>
    /// <param name="request">分析请求。</param>
    /// <param name="ct">取消令牌。</param>
    IAsyncEnumerable<AnalysisStreamEvent> AnalyzeStreamingAsync(AnalysisRequest request, CancellationToken ct);

    /// <summary>解释某包某字段。</summary>
    /// <param name="packetId">包 Id。</param>
    /// <param name="filterName">字段过滤名。</param>
    /// <param name="options">运行选项。</param>
    /// <param name="ct">取消令牌。</param>
    Task<AnalysisInsight> ExplainFieldAsync(long packetId, string filterName, AiRunOptions options, CancellationToken ct);

    /// <summary>验证改包后的回抓 / 对端响应。</summary>
    /// <param name="lineageId">轨迹 Id。</param>
    /// <param name="lineage">轨迹快照。</param>
    /// <param name="services">宿主服务。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<RecaptureVerification> VerifyModificationAsync(Guid lineageId, TrafficLineage lineage, IServiceProvider services, CancellationToken ct);
}
