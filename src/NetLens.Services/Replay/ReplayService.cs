namespace NetLens.Services.Replay;

using System.Net;
using System.Net.Sockets;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Flows;
using NetLens.Services.Query;

/// <summary>
/// 重放服务（主文档 §5 <c>ReplayService</c>）：组合 <see cref="IPacketSender"/> 与包/事务查询，
/// 把记录的 TCP/UDP 报文载荷或 HTTP 事务请求重新发送到原目标端点，并汇总成功/失败/跳过与进度。
/// 仅支持 TCP/UDP 应用层载荷与明文 http 事务；原始帧注入、TLS 客户端未实现时以跳过与警告如实标注。
/// 同时实现 <see cref="IReplayEngine"/>（主文档 §13.5.1 <c>ReplayResend</c> 通道）：以改后请求重放/新建连接发送。
/// </summary>
public sealed class ReplayService : IReplayEngine
{
    private const int MaxRepeatCount = 100;
    private const int MaxTargets = 10000;

    private static readonly Endpoint DefaultSource = new(IPAddress.Any, 0);

    private readonly IPacketSender _sender;
    private readonly ISessionStore _store;
    private readonly PacketInspectionService _inspections;
    private readonly TrafficQueryService _query;
    private readonly IProxyServer? _proxy;
    private readonly IClock _clock;

    /// <summary>构造重放服务。</summary>
    /// <param name="sender">发送器契约。</param>
    /// <param name="store">会话存储（无会话重放时枚举会话）。</param>
    /// <param name="inspections">单包检视服务（提取解析树与报文载荷）。</param>
    /// <param name="query">流量查询服务（拼装 HTTP 事务）。</param>
    /// <param name="proxy">代理服务器契约（可选；仅用于状态提示，不改变直连发送方式）。</param>
    /// <param name="clock">时钟（耗时统计）。</param>
    public ReplayService(
        IPacketSender sender,
        ISessionStore store,
        PacketInspectionService inspections,
        TrafficQueryService query,
        IProxyServer? proxy = null,
        IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(inspections);
        ArgumentNullException.ThrowIfNull(query);
        _sender = sender;
        _store = store;
        _inspections = inspections;
        _query = query;
        _proxy = proxy;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>执行一次发送计划；预期失败不抛异常，而是返回带 <see cref="SendResult.Error"/> 且 <see cref="SendResult.IsSuccess"/> 为 <c>false</c> 的回执。</summary>
    /// <param name="plan">发送计划。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<SendResult> SendAsync(SendPlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var result = await _sender.SendAsync(plan, ct).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            return result.Value!;
        }

        return new SendResult(
            plan.Id,
            plan.Transport,
            SentCount: 0,
            FailedCount: Math.Max(1, plan.RepeatCount),
            BytesSent: 0,
            TimeSpan.Zero,
            StoppedOnError: true,
            _clock.UtcNow,
            result.Error);
    }

    /// <summary>
    /// 以给定请求重放/新建连接发送（主文档 §13.5.1 <c>ReplayResend</c> 通道）：未指定目标端点时按请求 Host 解析，
    /// 仅支持明文 http；失败不抛异常，返回带 <see cref="ReplayResendResult.Error"/> 的结果。
    /// </summary>
    /// <param name="request">重放请求（可带语义编辑后的请求与目标端点）。</param>
    /// <param name="ct">取消令牌。</param>
    public async ValueTask<ReplayResendResult> ResendRequestAsync(ReplayResendRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var options = request.Options ?? new ReplayOptions();
        ValidateOptions(options);
        var startedAt = _clock.UtcNow;
        Endpoint target;
        if (request.TargetEndpoint is { } explicitTarget && explicitTarget.Address is not null && explicitTarget.Port is >= 1 and <= 65535)
        {
            target = explicitTarget;
        }
        else
        {
            var httpRequest = request.Request;
            var scheme = string.IsNullOrWhiteSpace(httpRequest.Scheme) ? Uri.UriSchemeHttp : httpRequest.Scheme;
            if (!string.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            {
                return Rejected("replay.unsupported_scheme", $"仅支持明文 http 请求重放（当前方案：{scheme}，未实现 TLS 客户端）。");
            }

            if (!TryParseAuthority(httpRequest.Host, 80, out var host, out var port))
            {
                return Rejected("replay.invalid_target", "请求缺少有效 Host，无法确定重放目标端点。");
            }

            var (address, error) = await ResolveHostAsync(host, ct).ConfigureAwait(false);
            if (address is null)
            {
                return Rejected("replay.resolve_failed", error ?? $"DNS 未返回地址：{host}");
            }

            target = new Endpoint(address, port);
        }

        var payload = BuildHttpRequestBytes(request.Request);
        var (send, response) = await ExchangeHttpAsync(target, payload, options, ct).ConfigureAwait(false);
        var elapsed = _clock.UtcNow - startedAt;
        var warnings = new List<string>();
        var proxyWarning = BuildProxyWarning();
        if (!string.IsNullOrWhiteSpace(proxyWarning))
        {
            warnings.Add(proxyWarning);
        }

        if (!send.IsSuccess)
        {
            warnings.Add($"重放发送失败：{send.Error?.Message ?? "发送失败"}");
        }
        else if (response is null)
        {
            warnings.Add("对端未回包或响应无法解析（已发送成功）。");
        }

        var summary = new ReplaySummary(
            1,
            1,
            send.IsSuccess ? 1 : 0,
            send.IsSuccess ? 0 : 1,
            0,
            send.BytesSent,
            elapsed,
            false,
            [],
            warnings.Count == 0 ? null : string.Join(" ", warnings));
        return new ReplayResendResult(send.IsSuccess, summary, send, target, send.Error, response);

        ReplayResendResult Rejected(string code, string message) =>
            new(false, null, null, null, new ErrorInfo(ErrorKind.Validation, code, message));
    }

    /// <summary>
    /// 按原始字节载荷写入目标并回读 HTTP 响应（改包后的封包验证）：复用明文 HTTP 交换实现，
    /// 不做请求语义解析，便于发送任意编辑后的字节；失败不抛异常，返回结构化错误。
    /// </summary>
    /// <param name="host">目标主机（域名或 IP 字面量，可含 <c>:port</c>）。</param>
    /// <param name="port">端口（<paramref name="host"/> 未给出端口时使用）。</param>
    /// <param name="payload">要发送的原始字节。</param>
    /// <param name="ct">取消令牌。</param>
    public async ValueTask<(SendResult Send, ReplayHttpResponse? Response)> ExchangeRawAsync(
        string host,
        int port,
        byte[] payload,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(payload);
        if (!TryParseAuthority(host, port, out var name, out var targetPort))
        {
            var failed = new SendResult(
                Guid.NewGuid(),
                SendTransport.Tcp,
                SentCount: 0,
                FailedCount: 1,
                BytesSent: 0,
                TimeSpan.Zero,
                StoppedOnError: true,
                _clock.UtcNow,
                new ErrorInfo(ErrorKind.Validation, "replay.invalid_target", $"目标主机无效：{host}"));
            return (failed, null);
        }

        var (address, error) = await ResolveHostAsync(name, ct).ConfigureAwait(false);
        if (address is null)
        {
            var failed = new SendResult(
                Guid.NewGuid(),
                SendTransport.Tcp,
                SentCount: 0,
                FailedCount: 1,
                BytesSent: 0,
                TimeSpan.Zero,
                StoppedOnError: true,
                _clock.UtcNow,
                new ErrorInfo(ErrorKind.Network, "replay.resolve_failed", error ?? $"DNS 未返回地址：{name}"));
            return (failed, null);
        }

        return await ExchangeHttpAsync(new Endpoint(address, targetPort), payload, new ReplayOptions(), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 明文 HTTP 单次交换（F255）：同一条连接上写请求并读响应快照；连接 / 读写失败返回结构化错误，
    /// 不抛异常（取消除外）。响应读不到不算失败，只把 <c>Response</c> 留空。
    /// </summary>
    private async Task<(SendResult Send, ReplayHttpResponse? Response)> ExchangeHttpAsync(
        Endpoint target,
        byte[] payload,
        ReplayOptions options,
        CancellationToken ct)
    {
        var planId = Guid.NewGuid();
        var startedAt = _clock.UtcNow;
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(target.Address!, target.Port, ct).ConfigureAwait(false);
            var stream = client.GetStream();
            await stream.WriteAsync(payload, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
            var response = await HttpResponseCapture.TryReadAsync(stream, ct).ConfigureAwait(false);
            return (new SendResult(
                planId,
                SendTransport.Tcp,
                SentCount: 1,
                FailedCount: 0,
                BytesSent: payload.Length,
                _clock.UtcNow - startedAt,
                StoppedOnError: false,
                _clock.UtcNow,
                Error: null), response);
        }
        catch (Exception ex) when ((ex is SocketException or IOException or OperationCanceledException) && !ct.IsCancellationRequested)
        {
            return (new SendResult(
                planId,
                SendTransport.Tcp,
                SentCount: 0,
                FailedCount: Math.Max(1, options.RepeatCount),
                BytesSent: 0,
                _clock.UtcNow - startedAt,
                StoppedOnError: true,
                _clock.UtcNow,
                new ErrorInfo(ErrorKind.Network, "replay.exchange_failed", $"重放交换失败：{ex.Message}")), null);
        }
    }

    /// <summary>按包 ID 列表重放各包的应用层载荷（TCP/UDP），返回汇总。</summary>
    /// <param name="packetIds">包 ID 列表（按给定顺序处理）。</param>
    /// <param name="options">重放选项。</param>
    /// <param name="progress">可选进度回调（每个处理的目标一次）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<ReplaySummary> ReplayPacketsAsync(
        IReadOnlyList<long> packetIds,
        ReplayOptions options,
        IProgress<ReplayProgress>? progress,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(packetIds);
        ArgumentNullException.ThrowIfNull(options);
        ValidateOptions(options);
        if (packetIds.Count == 0)
        {
            return Task.FromResult(EmptySummary());
        }

        return ExecuteAsync(packetIds, options, PreparePacketAsync, progress, BuildProxyWarning(), ct);
    }

    /// <summary>按事务 ID 列表重放 HTTP 请求（在指定抓包会话内定位事务）。</summary>
    /// <param name="sessionId">事务所属抓包会话。</param>
    /// <param name="exchangeIds">事务 ID 列表（按给定顺序处理）。</param>
    /// <param name="options">重放选项。</param>
    /// <param name="progress">可选进度回调。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<ReplaySummary> ReplayExchangesAsync(
        long sessionId,
        IReadOnlyList<long> exchangeIds,
        ReplayOptions options,
        IProgress<ReplayProgress>? progress,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(exchangeIds);
        ArgumentNullException.ThrowIfNull(options);
        if (sessionId <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "replay.invalid_session", $"会话 ID 非法：{sessionId}。"));
        }

        ValidateOptions(options);
        if (exchangeIds.Count == 0)
        {
            return Task.FromResult(EmptySummary());
        }

        return ReplayExchangesInSessionAsync(sessionId, exchangeIds, options, progress, ct);
    }

    /// <summary>
    /// 按事务 ID 列表重放 HTTP 请求（未指定会话）：依次扫描各抓包会话定位事务。
    /// 事务 ID 仅在会话内唯一，跨会话重号时取首个命中并给出提示；建议优先使用带 <c>sessionId</c> 的重载。
    /// </summary>
    /// <param name="exchangeIds">事务 ID 列表（按给定顺序处理）。</param>
    /// <param name="options">重放选项。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<ReplaySummary> ReplayExchangesAsync(IReadOnlyList<long> exchangeIds, ReplayOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(exchangeIds);
        ArgumentNullException.ThrowIfNull(options);
        ValidateOptions(options);
        if (exchangeIds.Count == 0)
        {
            return Task.FromResult(EmptySummary());
        }

        return ReplayExchangesAcrossSessionsAsync(exchangeIds, options, ct);
    }

    private async Task<ReplaySummary> ReplayExchangesInSessionAsync(
        long sessionId,
        IReadOnlyList<long> exchangeIds,
        ReplayOptions options,
        IProgress<ReplayProgress>? progress,
        CancellationToken ct)
    {
        var map = await LoadExchangesAsync(sessionId, exchangeIds, ct).ConfigureAwait(false);
        return await ExecuteAsync(
            exchangeIds,
            options,
            (id, token) => PrepareExchangeAsync(id, map, token),
            progress,
            BuildProxyWarning(),
            ct).ConfigureAwait(false);
    }

    private async Task<ReplaySummary> ReplayExchangesAcrossSessionsAsync(
        IReadOnlyList<long> exchangeIds,
        ReplayOptions options,
        CancellationToken ct)
    {
        var pending = new HashSet<long>();
        foreach (var id in exchangeIds)
        {
            if (id > 0)
            {
                pending.Add(id);
            }
        }

        var map = new Dictionary<long, Exchange>();
        if (pending.Count > 0)
        {
            var sessions = await _store.ListSessionsAsync(ct).ConfigureAwait(false);
            foreach (var session in sessions)
            {
                if (pending.Count == 0)
                {
                    break;
                }

                await foreach (var exchange in _query.QueryExchangesAsync(new ExchangeQuery(session.Id, MaxLimit: int.MaxValue), ct).ConfigureAwait(false))
                {
                    if (pending.Contains(exchange.Id) && !map.ContainsKey(exchange.Id))
                    {
                        map[exchange.Id] = exchange;
                    }
                }

                foreach (var id in map.Keys.ToArray())
                {
                    pending.Remove(id);
                }
            }
        }

        var warning = BuildProxyWarning();
        const string AmbiguityWarning = "未指定会话：事务 ID 按会话顺序匹配，跨会话重号时取首个命中。";
        var combined = string.IsNullOrWhiteSpace(warning) ? AmbiguityWarning : AmbiguityWarning + " " + warning;
        return await ExecuteAsync(
            exchangeIds,
            options,
            (id, token) => PrepareExchangeAsync(id, map, token),
            progress: null,
            combined,
            ct).ConfigureAwait(false);
    }

    private async Task<Dictionary<long, Exchange>> LoadExchangesAsync(long sessionId, IReadOnlyList<long> exchangeIds, CancellationToken ct)
    {
        var wanted = new HashSet<long>();
        foreach (var id in exchangeIds)
        {
            if (id > 0)
            {
                wanted.Add(id);
            }
        }

        var map = new Dictionary<long, Exchange>();
        if (wanted.Count == 0)
        {
            return map;
        }

        await foreach (var exchange in _query.QueryExchangesAsync(new ExchangeQuery(sessionId, MaxLimit: int.MaxValue), ct).ConfigureAwait(false))
        {
            if (wanted.Contains(exchange.Id))
            {
                map[exchange.Id] = exchange;
            }
        }

        return map;
    }

    private async Task<PreparedTarget> PreparePacketAsync(long packetId, CancellationToken ct)
    {
        var inspection = await _inspections.InspectAsync(packetId, ct).ConfigureAwait(false);
        if (inspection is null)
        {
            return PreparedTarget.Skip($"包不存在：{packetId}");
        }

        var record = inspection.Record;
        if (record.Buffer is null)
        {
            return PreparedTarget.Skip("包无可用字节");
        }

        var flowKey = record.FlowKey ?? inspection.Dissection?.FlowKey;
        if (flowKey is null)
        {
            return PreparedTarget.Skip("包缺少流信息，无法确定发送端点");
        }

        var dissection = inspection.Dissection;
        if (dissection is null)
        {
            return PreparedTarget.Skip("无法解析包载荷");
        }

        var key = flowKey.Value;
        var frame = record.Buffer.Memory;
        ReadOnlyMemory<byte> payload;
        SendTransport sendTransport;
        if (key.Transport == ProtocolId.Tcp)
        {
            var tcp = dissection.Layer("tcp");
            if (tcp is null || !TransportPayload.TryReadTcpSegment(tcp, frame, record.Timestamp, out var segment))
            {
                return PreparedTarget.Skip("无法提取 TCP 载荷");
            }

            payload = segment.Payload;
            if (payload.IsEmpty)
            {
                return PreparedTarget.Skip("TCP 段无应用层载荷");
            }

            sendTransport = SendTransport.Tcp;
        }
        else if (key.Transport == ProtocolId.Udp)
        {
            var udp = dissection.Layer("udp");
            if (udp is null)
            {
                return PreparedTarget.Skip("无法提取 UDP 载荷");
            }

            payload = TransportPayload.ReadUdpPayload(udp, frame);
            if (payload.IsEmpty)
            {
                return PreparedTarget.Skip("UDP 数据报无载荷");
            }

            sendTransport = SendTransport.Udp;
        }
        else
        {
            return PreparedTarget.Skip($"仅支持 TCP/UDP 载荷重放（不支持 {key.Transport}）");
        }

        var destination = key.Dst;
        if (destination is null || destination.Equals(IPAddress.Any) || destination.Equals(IPAddress.IPv6Any))
        {
            return PreparedTarget.Skip("包目的地址无效");
        }

        return PreparedTarget.Send(sendTransport, new Endpoint(destination, key.DstPort), payload.ToArray());
    }

    private static Task<PreparedTarget> PrepareExchangeAsync(long exchangeId, Dictionary<long, Exchange> map, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!map.TryGetValue(exchangeId, out var exchange))
        {
            return Task.FromResult(PreparedTarget.Skip($"事务不存在：{exchangeId}"));
        }

        var request = exchange.Request;
        var scheme = string.IsNullOrWhiteSpace(request.Scheme) ? Uri.UriSchemeHttp : request.Scheme;
        if (!string.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(PreparedTarget.Skip($"仅支持 http 事务重放（当前方案：{scheme}，未实现 TLS 客户端）"));
        }

        if (!TryParseAuthority(request.Host, 80, out var host, out var port))
        {
            return Task.FromResult(PreparedTarget.Skip("事务缺少有效 Host，无法确定目标端点"));
        }

        return ResolveAndBuildRequestAsync(host, port, request, ct);
    }

    private static async Task<PreparedTarget> ResolveAndBuildRequestAsync(
        string host,
        int port,
        HttpRequestData request,
        CancellationToken ct)
    {
        var (address, error) = await ResolveHostAsync(host, ct).ConfigureAwait(false);
        if (address is null)
        {
            return PreparedTarget.Skip(error ?? $"DNS 未返回地址：{host}");
        }

        return PreparedTarget.Send(SendTransport.Tcp, new Endpoint(address, port), BuildHttpRequestBytes(request));
    }

    private static async Task<(IPAddress? Address, string? Error)> ResolveHostAsync(string host, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var address))
        {
            return (address, null);
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
            var resolved = addresses.FirstOrDefault();
            return resolved is null ? (null, $"DNS 未返回地址：{host}") : (resolved, null);
        }
        catch (SocketException)
        {
            return (null, $"DNS 解析失败：{host}");
        }
        catch (ArgumentException)
        {
            return (null, $"主机名非法：{host}");
        }
    }

    private static byte[] BuildHttpRequestBytes(HttpRequestData request)
    {
        var method = string.IsNullOrWhiteSpace(request.Method) ? "GET" : request.Method.Trim();
        var path = string.IsNullOrEmpty(request.Path) ? "/" : request.Path;
        if (!path.StartsWith('/'))
        {
            path = "/" + path;
        }

        var query = request.QueryString ?? string.Empty;
        if (query.Length > 0)
        {
            if (query.StartsWith('?'))
            {
                query = query[1..];
            }

            if (query.Length > 0)
            {
                path = path + "?" + query;
            }
        }

        var version = string.IsNullOrWhiteSpace(request.HttpVersion) ? "HTTP/1.1" : request.HttpVersion.Trim();
        var headers = request.Headers;
        var body = request.Body.Raw;
        var builder = new StringBuilder();
        builder.Append(method).Append(' ').Append(path).Append(' ').Append(version).Append("\r\n");
        builder.Append(headers.ToRawString());
        if (!headers.Contains("Host") && !string.IsNullOrWhiteSpace(request.Host))
        {
            builder.Append("Host: ").Append(request.Host).Append("\r\n");
        }

        if (body.Length > 0 && !headers.Contains("Content-Length") && !headers.Contains("Transfer-Encoding"))
        {
            builder.Append("Content-Length: ").Append(body.Length).Append("\r\n");
        }

        if (!headers.Contains("Connection"))
        {
            builder.Append("Connection: close\r\n");
        }

        builder.Append("\r\n");
        var head = Encoding.Latin1.GetBytes(builder.ToString());
        if (body.IsEmpty)
        {
            return head;
        }

        var payload = new byte[head.Length + body.Length];
        head.CopyTo(payload, 0);
        body.Span.CopyTo(payload.AsSpan(head.Length));
        return payload;
    }

    private static bool TryParseAuthority(string authority, int defaultPort, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        if (string.IsNullOrWhiteSpace(authority))
        {
            return false;
        }

        var value = authority.Trim();
        if (value.StartsWith('['))
        {
            var close = value.IndexOf(']');
            if (close <= 1)
            {
                return false;
            }

            host = value[1..close];
            var rest = value[(close + 1)..];
            if (rest.Length == 0)
            {
                port = defaultPort;
            }
            else if (rest[0] == ':' && int.TryParse(rest[1..], out port))
            {
                // 已解析端口。
            }
            else
            {
                return false;
            }
        }
        else
        {
            var colon = value.LastIndexOf(':');
            if (colon > 0 && value.IndexOf(':') == colon)
            {
                host = value[..colon];
                if (!int.TryParse(value[(colon + 1)..], out port))
                {
                    return false;
                }
            }
            else
            {
                host = value;
                port = defaultPort;
            }
        }

        return host.Length > 0 && port is >= 1 and <= 65535;
    }

    private async Task<ReplaySummary> ExecuteAsync(
        IReadOnlyList<long> ids,
        ReplayOptions options,
        Func<long, CancellationToken, Task<PreparedTarget>> prepare,
        IProgress<ReplayProgress>? progress,
        string? baseWarning,
        CancellationToken ct)
    {
        var startedAt = _clock.UtcNow;
        var requested = ids.Count;
        var total = Math.Min(requested, options.MaxPackets);
        var truncated = requested > total;
        var succeeded = 0;
        var failed = 0;
        var attempted = 0;
        var skipped = truncated ? requested - total : 0;
        var unresolved = 0;
        long bytesSent = 0;
        var failedIds = new List<long>();
        var warnings = new List<string>();
        if (!string.IsNullOrWhiteSpace(baseWarning))
        {
            warnings.Add(baseWarning);
        }

        if (truncated)
        {
            warnings.Add($"超过 MaxPackets={options.MaxPackets} 的 {requested - total} 个目标已截断跳过。");
        }

        var stoppedEarly = false;
        string? lastError = null;
        for (var index = 0; index < total; index++)
        {
            ct.ThrowIfCancellationRequested();
            var id = ids[index];
            var prepared = await prepare(id, ct).ConfigureAwait(false);
            if (prepared.SkipReason is not null)
            {
                skipped++;
                unresolved++;
                failedIds.Add(id);
                progress?.Report(new ReplayProgress(index + 1, total, id, false, prepared.SkipReason));
                continue;
            }

            attempted++;
            var plan = new SendPlan(
                $"replay-{id}",
                prepared.Transport,
                DefaultSource,
                prepared.Target,
                prepared.Payload,
                options.RepeatCount,
                options.Interval,
                options.StopOnError,
                Guid.NewGuid());
            var result = await SendAsync(plan, ct).ConfigureAwait(false);
            bytesSent += result.BytesSent;
            if (result.IsSuccess)
            {
                succeeded++;
                progress?.Report(new ReplayProgress(index + 1, total, id, true));
            }
            else
            {
                failed++;
                failedIds.Add(id);
                lastError = result.Error?.Message ?? "发送失败";
                progress?.Report(new ReplayProgress(index + 1, total, id, false, lastError));
                if (options.StopOnError)
                {
                    stoppedEarly = true;
                    var remaining = total - index - 1;
                    if (remaining > 0)
                    {
                        skipped += remaining;
                        for (var rest = index + 1; rest < total; rest++)
                        {
                            failedIds.Add(ids[rest]);
                        }
                    }

                    break;
                }
            }
        }

        if (truncated)
        {
            for (var rest = total; rest < requested; rest++)
            {
                failedIds.Add(ids[rest]);
            }
        }

        if (stoppedEarly)
        {
            warnings.Add("按 StopOnError 在首次失败后停止，剩余目标未处理。");
        }

        if (unresolved > 0)
        {
            warnings.Add($"{unresolved} 个目标缺少必要数据而跳过（详见进度或 FailedIds）。");
        }

        if (lastError is not null)
        {
            warnings.Add($"最后一次发送失败：{lastError}");
        }

        var elapsed = _clock.UtcNow - startedAt;
        return new ReplaySummary(
            requested,
            attempted,
            succeeded,
            failed,
            skipped,
            bytesSent,
            elapsed,
            truncated,
            failedIds,
            warnings.Count == 0 ? null : string.Join(" ", warnings));
    }

    private static void ValidateOptions(ReplayOptions options)
    {
        if (options.RepeatCount is < 1 or > MaxRepeatCount)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "replay.invalid_repeat_count",
                $"重放次数非法：{options.RepeatCount}（应在 1–{MaxRepeatCount}）。"));
        }

        if (options.Interval < TimeSpan.Zero)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "replay.invalid_interval", "重放间隔不能为负。"));
        }

        if (options.MaxPackets is < 1 or > MaxTargets)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "replay.invalid_max_packets",
                $"最大处理目标数非法：{options.MaxPackets}（应在 1–{MaxTargets}）。"));
        }
    }

    private static ReplaySummary EmptySummary() =>
        new(0, 0, 0, 0, 0, 0, TimeSpan.Zero, false, [], null);

    private string? BuildProxyWarning()
    {
        if (_proxy is null)
        {
            return null;
        }

        return _proxy.Snapshot().Running
            ? "代理正在监听：重放按直连目标端点发送，不经过代理隧道。"
            : null;
    }

    private sealed record PreparedTarget(SendTransport Transport, Endpoint Target, byte[] Payload, string? SkipReason = null)
    {
        public static PreparedTarget Skip(string reason) => new(SendTransport.Tcp, default, [], reason);

        public static PreparedTarget Send(SendTransport transport, Endpoint target, byte[] payload) =>
            new(transport, target, payload);
    }
}
