namespace NetLens.Application.Mapping;

using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.Services.Classification;
using NetLens.Services.Follow;
using NetLens.Services.Query;

/// <summary>内核模型 → 应用层 DTO 的纯函数映射（无状态、无副作用）。</summary>
public static class DtoMapper
{
    /// <summary>映射会话。</summary>
    public static SessionDto ToDto(SessionInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return new SessionDto(
            info.Id,
            info.Name,
            info.Mode,
            info.SourceKind,
            info.StartedAt,
            info.EndedAt,
            info.State,
            info.PacketCount,
            info.ByteCount,
            info.SourceFile);
    }

    /// <summary>映射网络接口；<paramref name="isPrimary"/> 标记默认选卡（界面据此预选，避免选到虚拟网卡）。</summary>
    public static NetworkInterfaceDto ToDto(NetworkInterfaceInfo info, bool isPrimary = false)
    {
        ArgumentNullException.ThrowIfNull(info);
        var addresses = info.SafeAddresses.Count == 0
            ? (IReadOnlyList<string>)Array.Empty<string>()
            : [.. info.SafeAddresses];
        return new NetworkInterfaceDto(info.Id, info.Name, info.Description, info.IsLoopback, info.IsUp, addresses, isPrimary);
    }

    /// <summary>映射运行中进程。</summary>
    public static RunningAppDto ToDto(RunningProcessInfo process)
    {
        ArgumentNullException.ThrowIfNull(process);
        return new RunningAppDto(process.Pid, process.DisplayName, process.Path);
    }

    /// <summary>映射包列表行（<paramref name="summary"/> 为可选的单包列表摘要，缺省时 HTTP / 端点 / 信息字段为 <c>null</c>）。</summary>
    public static PacketRowDto ToRow(PacketRecord record, PacketRowSummary? summary = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        var owner = record.Ownership;
        var http = summary?.Http;
        return new PacketRowDto(
            record.Id,
            record.Sequence,
            record.Timestamp,
            record.TopProtocol,
            record.AppProtocol,
            record.FlowKey?.ToString(),
            record.CapturedLength,
            record.OriginalLength,
            record.Direction,
            record.Verdict,
            record.Experts.Count,
            owner?.ProcessName,
            owner?.Pid,
            owner is null ? null : OwnerKeyOf(owner.Confidence),
            http?.Method,
            http?.Host,
            http?.Path,
            http?.Status,
            summary?.ServerName,
            summary?.DnsQuery,
            summary?.Info,
            summary?.SrcIp,
            summary?.DstIp,
            summary?.SrcPort,
            summary?.DstPort,
            owner?.Path);
    }

    /// <summary>归属置信度 → 界面归属质量键（<c>exact</c> / <c>high</c> / <c>inferred</c> / <c>unknown</c>）。</summary>
    /// <param name="confidence">归属置信度。</param>
    public static string OwnerKeyOf(AttributionConfidence confidence) => confidence switch
    {
        AttributionConfidence.Exact => "exact",
        AttributionConfidence.High => "high",
        AttributionConfidence.Inferred => "inferred",
        _ => "unknown",
    };

    /// <summary>映射搜索命中。</summary>
    public static SearchHitDto ToDto(SearchHit hit)
    {
        ArgumentNullException.ThrowIfNull(hit);
        var spans = hit.Spans.Count == 0
            ? (IReadOnlyList<MatchSpanDto>)Array.Empty<MatchSpanDto>()
            : [.. hit.Spans.Select(span => new MatchSpanDto(span.Offset, span.Length))];
        return new SearchHitDto(
            hit.PacketId,
            hit.Sequence,
            hit.FlowId,
            hit.Location.ToString(),
            hit.Offset,
            hit.Length,
            hit.Snippet,
            spans);
    }

    /// <summary>映射专家信息。</summary>
    public static ExpertDto ToDto(ExpertInfo expert)
    {
        ArgumentNullException.ThrowIfNull(expert);
        return new ExpertDto(
            expert.Id,
            expert.Dissector,
            expert.Severity,
            expert.Summary,
            expert.Detail,
            expert.Offset,
            expert.Length,
            expert.SuggestedFilter);
    }

    /// <summary>映射字段。</summary>
    public static FieldDto ToDto(FieldNode field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return new FieldDto(
            field.FilterName,
            field.DisplayName,
            field.Offset,
            field.Length,
            field.Type,
            field.DisplayValue,
            field.FilterLiteral);
    }

    /// <summary>递归映射协议树节点。</summary>
    public static ProtocolNodeDto ToDto(ProtocolNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        var fields = node.Fields.Count == 0
            ? (IReadOnlyList<FieldDto>)Array.Empty<FieldDto>()
            : [.. node.Fields.Select(ToDto)];
        var children = node.Children.Count == 0
            ? (IReadOnlyList<ProtocolNodeDto>)Array.Empty<ProtocolNodeDto>()
            : [.. node.Children.Select(ToDto)];
        var experts = node.Experts.Count == 0
            ? (IReadOnlyList<ExpertDto>)Array.Empty<ExpertDto>()
            : [.. node.Experts.Select(ToDto)];
        return new ProtocolNodeDto(
            node.Id,
            node.FilterName,
            node.DisplayName,
            node.Offset,
            node.Length,
            node.Summary,
            fields,
            children,
            experts);
    }

    /// <summary>映射追踪流结果。</summary>
    public static FollowStreamDto ToDto(FollowStreamResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new FollowStreamDto(
            result.FlowId,
            result.Key.ToString(),
            result.Application,
            result.Text,
            result.ForwardBytes,
            result.ReverseBytes,
            result.GapCount,
            result.DatagramCount,
            result.PacketCount);
    }

    /// <summary>映射流摘要。</summary>
    public static FlowSummaryDto ToDto(FlowSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return new FlowSummaryDto(
            summary.FlowId,
            summary.Key.ToString(),
            summary.Application,
            summary.Packets,
            summary.Bytes,
            summary.FirstAt,
            summary.LastAt);
    }

    /// <summary>映射单包分类与着色结果。</summary>
    public static ClassificationDto ToDto(PacketClassification classification)
    {
        ArgumentNullException.ThrowIfNull(classification);
        var result = classification.Result;
        var evidence = result.Evidence.Count == 0
            ? (IReadOnlyList<ClassificationEvidenceDto>)Array.Empty<ClassificationEvidenceDto>()
            : [.. result.Evidence.Select(item => new ClassificationEvidenceDto(item.ClassifierId, item.Summary, item.Confidence))];
        return new ClassificationDto(
            result.PrimaryCategory,
            result.Categories,
            result.ContentType,
            result.Protocol,
            result.Risk,
            result.RiskTags,
            result.Confidence,
            evidence,
            result.Source.ToString(),
            classification.Color?.Background,
            classification.Color?.Foreground,
            classification.Color?.RuleId);
    }

    /// <summary>映射单包详情。</summary>
    public static PacketDetailDto ToDetail(PacketRecord record, DissectedPacket? dissection)
    {
        ArgumentNullException.ThrowIfNull(record);
        var outcome = dissection?.Outcome ?? DissectionOutcome.Unknown;
        var root = dissection is null ? null : ToDto(dissection.Root);
        var experts = record.Experts.Count == 0
            ? (IReadOnlyList<ExpertDto>)Array.Empty<ExpertDto>()
            : [.. record.Experts.Select(ToDto)];
        return new PacketDetailDto(
            record.Id,
            record.Sequence,
            record.SessionId,
            record.Timestamp,
            record.TopProtocol,
            record.AppProtocol,
            record.CapturedLength,
            record.OriginalLength,
            record.Direction,
            record.Verdict,
            outcome,
            root,
            experts);
    }

    /// <summary>映射 HTTP 会话列表行。</summary>
    public static ExchangeSummaryDto ToSummary(Exchange exchange)
    {
        ArgumentNullException.ThrowIfNull(exchange);
        return new ExchangeSummaryDto(
            exchange.Id,
            exchange.FlowId,
            exchange.Protocol,
            exchange.Request.Method,
            exchange.Request.Url.ToString(),
            exchange.Request.Host,
            exchange.Request.Path,
            exchange.Response?.StatusCode,
            exchange.Response?.ReasonPhrase,
            exchange.Request.Timestamp,
            exchange.Timing.Total?.TotalMilliseconds ?? 0,
            exchange.Request.Body.RawLength,
            exchange.Response?.Body.RawLength ?? 0,
            exchange.Error);
    }

    /// <summary>映射 HTTP 会话详情。</summary>
    public static ExchangeDetailDto ToDetail(Exchange exchange)
    {
        ArgumentNullException.ThrowIfNull(exchange);
        var request = exchange.Request;
        var requestDto = new ExchangeRequestDto(
            request.Method,
            request.Url.ToString(),
            request.HttpVersion,
            ToHeaders(request.Headers),
            PreviewBody(request.Body),
            request.Body.RawLength,
            request.Body.IsTruncated,
            request.Body.ContentType);
        var response = exchange.Response;
        var responseDto = response is null
            ? null
            : new ExchangeResponseDto(
                response.StatusCode,
                response.ReasonPhrase,
                response.HttpVersion,
                ToHeaders(response.Headers),
                PreviewBody(response.Body),
                response.Body.RawLength,
                response.Body.IsTruncated,
                response.Body.ContentType);
        return new ExchangeDetailDto(
            exchange.Id,
            exchange.FlowId,
            exchange.Protocol,
            exchange.Request.Timestamp,
            requestDto,
            responseDto,
            exchange.Timing.Total?.TotalMilliseconds ?? 0,
            exchange.Timing.TimeToFirstByte?.TotalMilliseconds,
            exchange.Timing.ContentDownload?.TotalMilliseconds,
            exchange.Connection?.Client.ToString(),
            exchange.Connection?.Server.ToString(),
            exchange.Error);
    }

    private static IReadOnlyList<ExchangeHeaderDto> ToHeaders(HttpHeaders headers)
    {
        if (headers.Count == 0)
        {
            return Array.Empty<ExchangeHeaderDto>();
        }

        var list = new List<ExchangeHeaderDto>(headers.Count);
        foreach (var entry in headers)
        {
            list.Add(new ExchangeHeaderDto(entry.Key, entry.Value));
        }

        return list;
    }

    private static string PreviewBody(BodyPayload body)
    {
        if (body.Raw.IsEmpty)
        {
            return string.Empty;
        }

        var text = body.AsText(null, 4096);
        return body.IsTruncated ? text + "\n…（已截断）" : text;
    }
}
