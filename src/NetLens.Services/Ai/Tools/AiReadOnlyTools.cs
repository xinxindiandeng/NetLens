namespace NetLens.Services.Ai.Tools;

using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Follow;
using NetLens.Services.Query;

/// <summary>内置只读 AI 工具集（M13）：会话概览 / 搜索包 / 包详情 / 流列表 / HTTP 事务 / 追踪流 / 统计 / 过滤建议。</summary>
internal sealed class GetSessionOverviewTool(TrafficQueryService query, ISessionStore store, FollowStreamService follow) : IAiTool
{
    public string Name => "get_session_overview";

    public string Description => "读取会话基本信息（名称、状态、包数、字节数、流数量）；入参 sessionId。";

    public async ValueTask<JsonElement> InvokeAsync(JsonElement arguments, CancellationToken ct)
    {
        var sessionId = AiToolJson.RequireInt64(arguments, "sessionId");
        var session = await store.GetSessionAsync(sessionId, ct).ConfigureAwait(false)
            ?? throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "session.not_found", $"会话 {sessionId} 不存在。"));
        var packetCount = await query.CountPacketsAsync(sessionId, ct).ConfigureAwait(false);
        var flows = await follow.ListFlowsAsync(sessionId, ct).ConfigureAwait(false);
        return AiToolJson.Serialize(new
        {
            sessionId,
            name = session.Name,
            state = session.State.ToString(),
            mode = session.Mode.ToString(),
            sourceKind = session.SourceKind.ToString(),
            startedAt = session.StartedAt,
            endedAt = session.EndedAt,
            packetCount,
            byteCount = session.ByteCount,
            flowCount = flows.Count,
            sourceFile = session.SourceFile,
        });
    }
}

/// <summary>只读工具：按协议 / 方向分页列出包摘要（最多 50 条，避免全量扫描）。</summary>
internal sealed class SearchPacketsTool(TrafficQueryService query) : IAiTool
{
    private const int MaxLimit = 50;

    public string Name => "search_packets";

    public string Description => "分页列出会话内包摘要（ID、序号、协议、方向、长度、专家数）；入参 sessionId，可选 limit（1–50）、protocol、direction。";

    public async ValueTask<JsonElement> InvokeAsync(JsonElement arguments, CancellationToken ct)
    {
        var sessionId = AiToolJson.RequireInt64(arguments, "sessionId");
        var requested = AiToolJson.OptionalInt64(arguments, "limit") ?? 20;
        if (requested <= 0 || requested > MaxLimit)
        {
            throw AiToolJson.Invalid("limit", $"必须在 1–{MaxLimit} 之间。");
        }

        var limit = (int)requested;
        ProtocolId? protocol = null;
        if (AiToolJson.OptionalString(arguments, "protocol") is { Length: > 0 } protocolText)
        {
            if (!Enum.TryParse<ProtocolId>(protocolText.Trim(), ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
            {
                throw AiToolJson.Invalid("protocol", $"未知协议「{protocolText}」。");
            }

            protocol = parsed;
        }

        PacketDirection? direction = null;
        if (AiToolJson.OptionalString(arguments, "direction") is { Length: > 0 } directionText)
        {
            if (!Enum.TryParse<PacketDirection>(directionText.Trim(), ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
            {
                throw AiToolJson.Invalid("direction", $"未知方向「{directionText}」。");
            }

            direction = parsed;
        }

        var packets = new List<object>();
        await foreach (var packet in query.QueryPacketsAsync(
            new PacketQuery(sessionId, Limit: limit, AppProtocol: protocol, Direction: direction), ct).ConfigureAwait(false))
        {
            if (packets.Count >= limit)
            {
                break;
            }

            packets.Add(new
            {
                id = packet.Id,
                sequence = packet.Sequence,
                timestamp = packet.Timestamp,
                topProtocol = packet.TopProtocol.ToString(),
                appProtocol = packet.AppProtocol.ToString(),
                direction = packet.Direction.ToString(),
                capturedLength = packet.CapturedLength,
                verdict = packet.Verdict.ToString(),
                flowId = packet.FlowId,
                experts = packet.Experts.Count,
            });
        }

        return AiToolJson.Serialize(new { sessionId, limit, count = packets.Count, packets });
    }
}

/// <summary>只读工具：取单个包详情（协议、长度、判定、专家、标签、备注）。</summary>
internal sealed class GetPacketDetailTool(TrafficQueryService query) : IAiTool
{
    public string Name => "get_packet_detail";

    public string Description => "读取单个数据包详情（协议、方向、长度、判定、专家提示、标签、备注）；入参 packetId。";

    public async ValueTask<JsonElement> InvokeAsync(JsonElement arguments, CancellationToken ct)
    {
        var packetId = AiToolJson.RequireInt64(arguments, "packetId");
        var packet = await query.GetPacketAsync(packetId, ct).ConfigureAwait(false)
            ?? throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "packet.not_found", $"数据包 {packetId} 不存在。"));
        return AiToolJson.Serialize(new
        {
            id = packet.Id,
            sessionId = packet.SessionId,
            sequence = packet.Sequence,
            timestamp = packet.Timestamp,
            flowId = packet.FlowId,
            topProtocol = packet.TopProtocol.ToString(),
            appProtocol = packet.AppProtocol.ToString(),
            direction = packet.Direction.ToString(),
            verdict = packet.Verdict.ToString(),
            capturedLength = packet.CapturedLength,
            originalLength = packet.OriginalLength,
            experts = packet.Experts.Select(expert => new
            {
                id = expert.Id,
                dissector = expert.Dissector,
                severity = expert.Severity.ToString(),
                summary = expert.Summary,
                detail = expert.Detail,
                suggestedFilter = expert.SuggestedFilter,
            }).ToList(),
            tags = packet.Tags,
            note = packet.Note,
        });
    }
}

/// <summary>只读工具：列出会话内流摘要，可按 flowId 过滤。</summary>
internal sealed class GetFlowTool(FollowStreamService follow) : IAiTool
{
    private const int MaxFlows = 50;

    public string Name => "get_flow";

    public string Description => "列出会话内流摘要（端点、应用层协议、包数、字节数）；入参 sessionId，可选 flowId。";

    public async ValueTask<JsonElement> InvokeAsync(JsonElement arguments, CancellationToken ct)
    {
        var sessionId = AiToolJson.RequireInt64(arguments, "sessionId");
        var flowId = AiToolJson.OptionalInt64(arguments, "flowId");
        var flows = await follow.ListFlowsAsync(sessionId, ct).ConfigureAwait(false);
        IEnumerable<FlowSummary> selected = flows;
        if (flowId is { } id)
        {
            selected = flows.Where(item => item.FlowId == id);
            if (!selected.Any())
            {
                throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "flow.not_found", $"会话 {sessionId} 中不存在流 {id}。"));
            }
        }

        var items = selected.Take(MaxFlows).Select(item => new
        {
            flowId = item.FlowId,
            application = item.Application.ToString(),
            transport = item.Key.Transport.ToString(),
            src = item.Key.Src.ToString(),
            srcPort = item.Key.SrcPort,
            dst = item.Key.Dst.ToString(),
            dstPort = item.Key.DstPort,
            packets = item.Packets,
            bytes = item.Bytes,
            firstAt = item.FirstAt,
            lastAt = item.LastAt,
        }).ToList();
        return AiToolJson.Serialize(new { sessionId, flowId, total = flows.Count, count = items.Count, flows = items });
    }
}

/// <summary>只读工具：取单条 HTTP 事务摘要（方法、URL、状态码、头数量与体长度）。</summary>
internal sealed class GetExchangeTool(TrafficQueryService query) : IAiTool
{
    public string Name => "get_exchange";

    public string Description => "读取单条 HTTP 事务摘要（请求方法、URL、状态码、头数量、体长度）；入参 sessionId 与 exchangeId。";

    public async ValueTask<JsonElement> InvokeAsync(JsonElement arguments, CancellationToken ct)
    {
        var sessionId = AiToolJson.RequireInt64(arguments, "sessionId");
        var exchangeId = AiToolJson.RequireInt64(arguments, "exchangeId");
        var exchange = await query.GetExchangeAsync(sessionId, exchangeId, ct).ConfigureAwait(false)
            ?? throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "exchange.not_found", $"会话 {sessionId} 中不存在事务 {exchangeId}。"));
        var request = exchange.Request;
        object? response = exchange.Response is { } item
            ? new
            {
                statusCode = item.StatusCode,
                reasonPhrase = item.ReasonPhrase,
                httpVersion = item.HttpVersion,
                headerCount = item.Headers.Count,
                bodyBytes = item.Body.RawLength,
                timestamp = item.Timestamp,
                isComplete = item.IsComplete,
            }
            : null;
        return AiToolJson.Serialize(new
        {
            id = exchange.Id,
            flowId = exchange.FlowId,
            protocol = exchange.Protocol,
            request = new
            {
                method = request.Method,
                url = request.Url.ToString(),
                host = request.Host,
                path = request.Path,
                httpVersion = request.HttpVersion,
                headerCount = request.Headers.Count,
                bodyBytes = request.Body.RawLength,
                timestamp = request.Timestamp,
            },
            response,
            error = exchange.Error,
        });
    }
}

/// <summary>只读工具：追踪指定流并返回格式化文本（单次上限 64 KB，返回文本截断到 4000 字符）。</summary>
internal sealed class FollowStreamTool(FollowStreamService follow) : IAiTool
{
    private const int MaxTextChars = 4000;
    private const int DefaultMaxBytes = 16 * 1024;
    private const int MaxBytesLimit = 64 * 1024;

    public string Name => "follow_stream";

    public string Description => "追踪指定流并返回格式化文本与字节统计；入参 sessionId、flowId，可选 maxBytes（≤65536）。";

    public async ValueTask<JsonElement> InvokeAsync(JsonElement arguments, CancellationToken ct)
    {
        var sessionId = AiToolJson.RequireInt64(arguments, "sessionId");
        var flowId = AiToolJson.RequireInt64(arguments, "flowId");
        var requested = AiToolJson.OptionalInt64(arguments, "maxBytes") ?? DefaultMaxBytes;
        if (requested <= 0 || requested > MaxBytesLimit)
        {
            throw AiToolJson.Invalid("maxBytes", $"必须在 1–{MaxBytesLimit} 之间。");
        }

        var result = await follow.FollowAsync(sessionId, flowId, new FollowOptions(MaxBytes: (int)requested), ct).ConfigureAwait(false);
        var text = result.Text.Length <= MaxTextChars ? result.Text : result.Text[..MaxTextChars] + "\n…（已截断）";
        return AiToolJson.Serialize(new
        {
            flowId = result.FlowId,
            application = result.Application.ToString(),
            packetCount = result.PacketCount,
            forwardBytes = result.ForwardBytes,
            reverseBytes = result.ReverseBytes,
            gapCount = result.GapCount,
            datagramCount = result.DatagramCount,
            truncated = result.Text.Length > MaxTextChars,
            text,
        });
    }
}

/// <summary>只读工具：会话统计（包数、字节数、流数量与抽样协议分布）。</summary>
internal sealed class GetStatisticsTool(TrafficQueryService query, ISessionStore store, FollowStreamService follow) : IAiTool
{
    private const int SampleLimit = 2000;

    public string Name => "get_statistics";

    public string Description => "读取会话统计（包数、字节数、流数量与抽样协议分布）；入参 sessionId。";

    public async ValueTask<JsonElement> InvokeAsync(JsonElement arguments, CancellationToken ct)
    {
        var sessionId = AiToolJson.RequireInt64(arguments, "sessionId");
        var session = await store.GetSessionAsync(sessionId, ct).ConfigureAwait(false)
            ?? throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "session.not_found", $"会话 {sessionId} 不存在。"));
        var packetCount = await query.CountPacketsAsync(sessionId, ct).ConfigureAwait(false);
        var flows = await follow.ListFlowsAsync(sessionId, ct).ConfigureAwait(false);
        var histogram = new Dictionary<string, int>(StringComparer.Ordinal);
        var sampled = 0;
        await foreach (var packet in query.QueryPacketsAsync(new PacketQuery(sessionId, Limit: SampleLimit), ct).ConfigureAwait(false))
        {
            sampled++;
            var key = packet.AppProtocol == ProtocolId.Unknown ? packet.TopProtocol.ToString() : packet.AppProtocol.ToString();
            histogram[key] = histogram.TryGetValue(key, out var count) ? count + 1 : 1;
        }

        var protocols = histogram
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Take(10)
            .Select(pair => new { protocol = pair.Key, packets = pair.Value })
            .ToList();
        return AiToolJson.Serialize(new
        {
            sessionId,
            packetCount,
            byteCount = session.ByteCount,
            flowCount = flows.Count,
            sampledPackets = sampled,
            protocols,
        });
    }
}

/// <summary>只读工具：把自然语言筛选需求映射为显示过滤器建议（确定性关键词映射，不联网）。</summary>
internal sealed class GenerateDisplayFilterTool : IAiTool
{
    public string Name => "generate_display_filter";

    public string Description => "把自然语言筛选需求映射为显示过滤器建议；入参 text（如「看 5xx 响应」）。";

    public ValueTask<JsonElement> InvokeAsync(JsonElement arguments, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var text = AiToolJson.OptionalString(arguments, "text");
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.invalid_prompt", "自然语言描述不能为空。"));
        }

        var suggestion = AssistantEngine.SuggestFilter(text);
        return ValueTask.FromResult(AiToolJson.Serialize(new { filter = suggestion.Filter, rationale = suggestion.Rationale }));
    }
}
