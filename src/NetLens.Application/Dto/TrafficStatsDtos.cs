namespace NetLens.Application.Dto;

/// <summary>协议 / 应用聚合项。</summary>
/// <param name="Protocol">协议或应用名。</param>
/// <param name="Packets">包数。</param>
/// <param name="Bytes">捕获字节数。</param>
public sealed record ProtocolCountDto(string Protocol, int Packets, long Bytes);

/// <summary>端点聚合项。</summary>
/// <param name="Endpoint">端点文本（<c>ip:port</c>）。</param>
/// <param name="Packets">包数。</param>
/// <param name="Bytes">捕获字节数。</param>
public sealed record EndpointCountDto(string Endpoint, int Packets, long Bytes);

/// <summary>包长分布桶。</summary>
/// <param name="Label">展示标签。</param>
/// <param name="MinLength">最小长度（含）。</param>
/// <param name="MaxLength">最大长度（含）。</param>
/// <param name="Packets">包数。</param>
/// <param name="Bytes">捕获字节数。</param>
public sealed record PacketLengthBucketDto(string Label, int MinLength, int MaxLength, int Packets, long Bytes);

/// <summary>会话统计快照 DTO（统计面板 / CLI 用）。</summary>
public sealed record SessionStatisticsDto(
    long SessionId,
    string SessionName,
    int PacketCount,
    long CapturedBytes,
    long OriginalBytes,
    int Outbound,
    int Inbound,
    int Passed,
    int Blocked,
    int Modified,
    int FlowCount,
    int ExpertTotal,
    int PacketsWithExperts,
    IReadOnlyList<ProtocolCountDto> Protocols,
    IReadOnlyList<ProtocolCountDto> Applications,
    IReadOnlyList<EndpointCountDto> TopSources,
    IReadOnlyList<EndpointCountDto> TopDestinations,
    IReadOnlyList<PacketLengthBucketDto> LengthBuckets);
