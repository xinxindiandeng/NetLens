namespace NetLens.Kernel.Models;

/// <summary>管线内统一包记录（不可变；Sequence 是会话内顺序事实源）。</summary>
public sealed record PacketRecord
{
    /// <summary>全局唯一包标识。</summary>
    public long Id { get; init; }

    /// <summary>所属会话。</summary>
    public long SessionId { get; init; }

    /// <summary>会话内连续序号（由 CaptureSequencer 分配，唯一顺序依据）。</summary>
    public long Sequence { get; init; }

    /// <summary>包字节缓冲。</summary>
    public PacketBuffer? Buffer { get; init; }

    /// <summary>所属流键。</summary>
    public FlowKey? FlowKey { get; init; }

    /// <summary>所属流 ID。</summary>
    public long? FlowId { get; init; }

    /// <summary>最外层已识别协议。</summary>
    public ProtocolId TopProtocol { get; init; }

    /// <summary>应用层协议。</summary>
    public ProtocolId AppProtocol { get; init; }

    /// <summary>处理结论。</summary>
    public PacketVerdict Verdict { get; init; }

    /// <summary>专家信息。</summary>
    public IReadOnlyList<ExpertInfo> Experts { get; init; } = Array.Empty<ExpertInfo>();

    /// <summary>标签。</summary>
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();

    /// <summary>是否书签。</summary>
    public bool IsBookmarked { get; init; }

    /// <summary>备注。</summary>
    public string? Note { get; init; }

    /// <summary>是否迟到包（追加尾部、不重排）。</summary>
    public bool IsLateArrival { get; init; }

    /// <summary>抓包时间戳。</summary>
    public DateTimeOffset Timestamp { get; init; }

    /// <summary>捕获长度。</summary>
    public int CapturedLength { get; init; }

    /// <summary>线上原始长度。</summary>
    public int OriginalLength { get; init; }

    /// <summary>方向。</summary>
    public PacketDirection Direction { get; init; }

    /// <summary>抓包源类型。</summary>
    public CaptureSourceKind SourceKind { get; init; }

    /// <summary>进程归属（按应用抓包时填充；未启用应用归属时为 <c>null</c>；随包落库并可经查询读回，供应用维度汇总）。</summary>
    public PacketOwnership? Ownership { get; init; }

    /// <summary>链路层类型。</summary>
    public int LinkType { get; init; }
}
