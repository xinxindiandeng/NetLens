namespace NetLens.Services.Statistics;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>协议聚合项（按包数与字节数）。</summary>
/// <param name="Protocol">协议标识或应用协议名。</param>
/// <param name="Packets">包数。</param>
/// <param name="Bytes">捕获字节数。</param>
public sealed record ProtocolStatistics(string Protocol, int Packets, long Bytes);

/// <summary>端点聚合项。</summary>
/// <param name="Endpoint">端点文本（<c>ip:port</c>，IPv6 带方括号）。</param>
/// <param name="Packets">包数。</param>
/// <param name="Bytes">捕获字节数。</param>
public sealed record EndpointStatistics(string Endpoint, int Packets, long Bytes);

/// <summary>包长分布桶（闭区间）。</summary>
/// <param name="Label">展示标签。</param>
/// <param name="MinLength">最小捕获字节数（含）。</param>
/// <param name="MaxLength">最大捕获字节数（含）。</param>
/// <param name="Packets">包数。</param>
/// <param name="Bytes">捕获字节数。</param>
public sealed record PacketLengthBucket(string Label, int MinLength, int MaxLength, int Packets, long Bytes);

/// <summary>会话统计结果（只读聚合快照，§5 <c>StatisticsService</c>）。</summary>
public sealed record SessionStatistics(
    long SessionId,
    string SessionName,
    int PacketCount,
    long CapturedBytes,
    long OriginalBytes,
    int Outbound,
    int Inbound,
    int UnknownDirection,
    int Passed,
    int Blocked,
    int Modified,
    int Dropped,
    int ExpertTotal,
    int PacketsWithExperts,
    int FlowCount,
    IReadOnlyList<ProtocolStatistics> Protocols,
    IReadOnlyList<ProtocolStatistics> Applications,
    IReadOnlyList<EndpointStatistics> TopSources,
    IReadOnlyList<EndpointStatistics> TopDestinations,
    IReadOnlyList<PacketLengthBucket> LengthBuckets)
{
    /// <summary>风险信号：带专家提示的包数（只统计既有专家信息，不推断）。</summary>
    public int RiskyPackets => PacketsWithExperts;
}

/// <summary>对话矩阵单元（有向：源端点 → 目的端点）。</summary>
/// <param name="Source">源端点文本。</param>
/// <param name="Destination">目的端点文本。</param>
/// <param name="Packets">包数。</param>
/// <param name="Bytes">捕获字节数。</param>
public sealed record ConversationCell(string Source, string Destination, int Packets, long Bytes);

/// <summary>对话矩阵（端点集合 + 有向聚合单元）。</summary>
/// <param name="Nodes">全部端点（按总字节数降序，其次名称）。</param>
/// <param name="Cells">有向对话单元（按字节数降序，其次源/目的）。</param>
public sealed record ConversationMatrix(IReadOnlyList<string> Nodes, IReadOnlyList<ConversationCell> Cells);

/// <summary>
/// 统计服务（主文档 §5）：对会话内包做只读聚合——会话概览、协议/应用/端点排行、包长分布与对话矩阵；
/// 无状态、不写存储、不反写关联表（§5.1），读取经 <see cref="ISessionStore"/> 分页进行。
/// </summary>
public sealed class StatisticsService
{
    private const int TopEndpointCount = 10;

    private static readonly (string Label, int Min, int Max)[] LengthBuckets =
    [
        ("≤64 B", 0, 64),
        ("65–128 B", 65, 128),
        ("129–256 B", 129, 256),
        ("257–512 B", 257, 512),
        ("513–1024 B", 513, 1024),
        ("1025–1500 B", 1025, 1500),
        (">1500 B", 1501, int.MaxValue),
    ];

    private readonly ISessionStore _store;

    /// <summary>构造统计服务。</summary>
    /// <param name="store">会话存储（只读分页聚合）。</param>
    public StatisticsService(ISessionStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>取会话统计；会话不存在返回 NotFound。</summary>
    /// <param name="sessionId">会话 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<SessionStatistics>> GetSessionStatisticsAsync(long sessionId, CancellationToken ct)
    {
        if (sessionId <= 0)
        {
            return Result<SessionStatistics>.Failure(new ErrorInfo(ErrorKind.Validation, "stats.invalid_session", $"会话 ID 非法：{sessionId}。"));
        }

        var session = await _store.GetSessionAsync(sessionId, ct).ConfigureAwait(false);
        if (session is null)
        {
            return Result<SessionStatistics>.Failure(new ErrorInfo(ErrorKind.NotFound, "stats.session_not_found", $"会话不存在：{sessionId}。"));
        }

        var packetCount = 0;
        long capturedBytes = 0;
        long originalBytes = 0;
        var outbound = 0;
        var inbound = 0;
        var unknownDirection = 0;
        var passed = 0;
        var blocked = 0;
        var modified = 0;
        var dropped = 0;
        var expertTotal = 0;
        var packetsWithExperts = 0;
        var flowIds = new HashSet<long>();
        var protocols = new Dictionary<string, (int Packets, long Bytes)>(StringComparer.Ordinal);
        var applications = new Dictionary<string, (int Packets, long Bytes)>(StringComparer.Ordinal);
        var sources = new Dictionary<string, (int Packets, long Bytes)>(StringComparer.Ordinal);
        var destinations = new Dictionary<string, (int Packets, long Bytes)>(StringComparer.Ordinal);
        var buckets = new int[LengthBuckets.Length];
        var bucketBytes = new long[LengthBuckets.Length];

        await foreach (var packet in EnumerateAsync(sessionId, ct).ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            packetCount++;
            capturedBytes += packet.CapturedLength;
            originalBytes += packet.OriginalLength;
            switch (packet.Direction)
            {
                case PacketDirection.Outbound:
                    outbound++;
                    break;
                case PacketDirection.Inbound:
                    inbound++;
                    break;
                default:
                    unknownDirection++;
                    break;
            }

            switch (packet.Verdict)
            {
                case PacketVerdict.Pass:
                    passed++;
                    break;
                case PacketVerdict.Blocked:
                    blocked++;
                    break;
                case PacketVerdict.Modified:
                    modified++;
                    break;
                case PacketVerdict.Dropped:
                    dropped++;
                    break;
                default:
                    break;
            }

            expertTotal += packet.Experts.Count;
            if (packet.Experts.Count > 0)
            {
                packetsWithExperts++;
            }

            if (packet.FlowId is { } flowId)
            {
                flowIds.Add(flowId);
            }

            Accumulate(protocols, packet.TopProtocol.ToString(), packet.CapturedLength);
            Accumulate(applications, packet.AppProtocol.ToString(), packet.CapturedLength);
            if (packet.FlowKey is { } key)
            {
                Accumulate(sources, new Endpoint(key.Src, key.SrcPort).ToString(), packet.CapturedLength);
                Accumulate(destinations, new Endpoint(key.Dst, key.DstPort).ToString(), packet.CapturedLength);
            }

            for (var i = 0; i < LengthBuckets.Length; i++)
            {
                if (packet.CapturedLength >= LengthBuckets[i].Min && packet.CapturedLength <= LengthBuckets[i].Max)
                {
                    buckets[i]++;
                    bucketBytes[i] += packet.CapturedLength;
                    break;
                }
            }
        }

        var lengthStats = new List<PacketLengthBucket>(LengthBuckets.Length);
        for (var i = 0; i < LengthBuckets.Length; i++)
        {
            lengthStats.Add(new PacketLengthBucket(
                LengthBuckets[i].Label,
                LengthBuckets[i].Min,
                LengthBuckets[i].Max,
                buckets[i],
                bucketBytes[i]));
        }

        return Result<SessionStatistics>.Success(new SessionStatistics(
            sessionId,
            session.Name,
            packetCount,
            capturedBytes,
            originalBytes,
            outbound,
            inbound,
            unknownDirection,
            passed,
            blocked,
            modified,
            dropped,
            expertTotal,
            packetsWithExperts,
            flowIds.Count,
            ToRankedProtocols(protocols),
            ToRankedProtocols(applications),
            ToTopEndpoints(sources),
            ToTopEndpoints(destinations),
            lengthStats));
    }

    /// <summary>取会话对话矩阵；会话不存在返回 NotFound，无流键的包不参与矩阵（但会话存在时返回空矩阵）。</summary>
    /// <param name="sessionId">会话 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<ConversationMatrix>> GetConversationMatrixAsync(long sessionId, CancellationToken ct)
    {
        if (sessionId <= 0)
        {
            return Result<ConversationMatrix>.Failure(new ErrorInfo(ErrorKind.Validation, "stats.invalid_session", $"会话 ID 非法：{sessionId}。"));
        }

        var session = await _store.GetSessionAsync(sessionId, ct).ConfigureAwait(false);
        if (session is null)
        {
            return Result<ConversationMatrix>.Failure(new ErrorInfo(ErrorKind.NotFound, "stats.session_not_found", $"会话不存在：{sessionId}。"));
        }

        var cells = new Dictionary<(string Source, string Destination), (int Packets, long Bytes)>();
        var nodeBytes = new Dictionary<string, long>(StringComparer.Ordinal);
        await foreach (var packet in EnumerateAsync(sessionId, ct).ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            if (packet.FlowKey is not { } key)
            {
                continue;
            }

            var source = new Endpoint(key.Src, key.SrcPort).ToString();
            var destination = new Endpoint(key.Dst, key.DstPort).ToString();
            var cellKey = (source, destination);
            cells[cellKey] = cells.TryGetValue(cellKey, out var existing)
                ? (existing.Packets + 1, existing.Bytes + packet.CapturedLength)
                : (1, packet.CapturedLength);
            nodeBytes[source] = nodeBytes.GetValueOrDefault(source) + packet.CapturedLength;
            nodeBytes[destination] = nodeBytes.GetValueOrDefault(destination) + packet.CapturedLength;
        }

        var nodes = nodeBytes
            .OrderByDescending(static pair => pair.Value)
            .ThenBy(static pair => pair.Key, StringComparer.Ordinal)
            .Select(static pair => pair.Key)
            .ToList();
        var matrixCells = cells
            .OrderByDescending(static pair => pair.Value.Bytes)
            .ThenByDescending(static pair => pair.Value.Packets)
            .ThenBy(static pair => pair.Key.Source, StringComparer.Ordinal)
            .ThenBy(static pair => pair.Key.Destination, StringComparer.Ordinal)
            .Select(static pair => new ConversationCell(pair.Key.Source, pair.Key.Destination, pair.Value.Packets, pair.Value.Bytes))
            .ToList();
        return Result<ConversationMatrix>.Success(new ConversationMatrix(nodes, matrixCells));
    }

    private async IAsyncEnumerable<PacketRecord> EnumerateAsync(long sessionId, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        long? after = null;
        while (true)
        {
            var scanned = 0;
            await foreach (var packet in _store.QueryPacketsAsync(new PacketQuery(sessionId, after, PacketQuery.MaxLimit), ct).ConfigureAwait(false))
            {
                scanned++;
                after = packet.Sequence;
                yield return packet;
            }

            if (scanned < PacketQuery.MaxLimit)
            {
                yield break;
            }
        }
    }

    private static void Accumulate(Dictionary<string, (int Packets, long Bytes)> map, string key, int length) =>
        map[key] = map.TryGetValue(key, out var existing)
            ? (existing.Packets + 1, existing.Bytes + length)
            : (1, length);

    private static IReadOnlyList<ProtocolStatistics> ToRankedProtocols(Dictionary<string, (int Packets, long Bytes)> map) =>
    [
        .. map
            .Select(static pair => new ProtocolStatistics(pair.Key, pair.Value.Packets, pair.Value.Bytes))
            .OrderByDescending(static item => item.Bytes)
            .ThenByDescending(static item => item.Packets)
            .ThenBy(static item => item.Protocol, StringComparer.Ordinal),
    ];

    private static IReadOnlyList<EndpointStatistics> ToTopEndpoints(Dictionary<string, (int Packets, long Bytes)> map) =>
    [
        .. map
            .Select(static pair => new EndpointStatistics(pair.Key, pair.Value.Packets, pair.Value.Bytes))
            .OrderByDescending(static item => item.Bytes)
            .ThenByDescending(static item => item.Packets)
            .ThenBy(static item => item.Endpoint, StringComparer.Ordinal)
            .Take(TopEndpointCount),
    ];
}
