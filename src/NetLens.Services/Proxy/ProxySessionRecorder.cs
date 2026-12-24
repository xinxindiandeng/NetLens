namespace NetLens.Services.Proxy;

using System.Globalization;
using NetLens.Kernel.Boundary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Capture;
using NetLens.Modules.Dissection;
using NetLens.Modules.Flows;
using NetLens.Services.Processing;
using NetLens.Services.Query;

/// <summary>
/// 代理明文落库器（主文档 §4.4 <c>ProxySessionRecorder</c>）：实现 <see cref="IProxyPlaintextSink"/>，
/// 把代理观测到的每条连接（HTTP 转发与 HTTPS 解密）的明文块合成为以太网/IPv4/TCP 帧，经
/// <see cref="TrafficProcessingService"/> 走统一管线（解析 → 流归属 → 追加存储）落入代理会话，
/// 使既有 HTTP 会话拼装、查询与导出无需改动即可看到代理流量。
/// </summary>
/// <remarks>
/// 会话以 <see cref="CaptureMode.Proxy"/> / <see cref="CaptureSourceKind.Proxy"/> 创建；每个连接对应一条合成 TCP 流
/// （三次握手 + 明文分段 + 四次挥手）。所有回调串行化（单信号量），保证序号与帧顺序稳定；
/// 回调抛出的异常由代理侧隔离，不阻断转发。未开启会话时首个连接会按时间自动开启会话。
/// 同时实现 <see cref="IProxyExchangeSink"/> 与 <see cref="IExchangeSink"/>：接收 MITM 内 HTTP/2 帧解析完成的事务
/// （逐次上报或经 <c>ExchangeBatchPump</c> 攒批提交）与 WebSocket 消息批，按连接/事务/消息计数并写入摘要。
/// </remarks>
public sealed class ProxySessionRecorder : IProxyPlaintextSink, IProxyExchangeSink, IExchangeSink, IDisposable
{
    private const string Category = "NetLens.Services.Proxy.ProxySessionRecorder";
    private const int ClientPortBase = 50000;
    private const int ClientPortRange = 15000;

    private readonly ISessionStore _store;
    private readonly PacketBufferPool _pool;
    private readonly DissectorPipeline _pipeline;
    private readonly FlowTable _flows;
    private readonly ILogSink _log;
    private readonly SystemClock _clock = SystemClock.Instance;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<long, ProxyConnectionFrames> _connections = [];

    private CaptureSequencer _sequencer = new();
    private TrafficProcessingService? _processing;
    private ProxyRecordingSummary? _summary;
    private long _sessionId;
    private long _sourceSequence;
    private long _lastTimestampTicks;
    private long _packets;
    private long _bytes;
    private int _nextClientPort;
    private int _connectionsOpened;
    private int _decrypted;
    private int _http2Connections;
    private long _http2Exchanges;
    private long _webSocketMessages;

    /// <summary>构造代理明文落库器。</summary>
    /// <param name="store">会话存储（合成帧写入的落点）。</param>
    /// <param name="pool">包缓冲池。</param>
    /// <param name="pipeline">解析管线（与实时抓包共用）。</param>
    /// <param name="flows">流表（与实时抓包共用）。</param>
    /// <param name="log">日志落点（可选）。</param>
    public ProxySessionRecorder(
        ISessionStore store,
        PacketBufferPool pool,
        DissectorPipeline pipeline,
        FlowTable flows,
        ILogSink? log = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(flows);
        _store = store;
        _pool = pool;
        _pipeline = pipeline;
        _flows = flows;
        _log = log ?? NullLogSink.Instance;
    }

    /// <summary>当前（或最近一次）代理会话 ID；从未开启为 0。</summary>
    public long SessionId => _sessionId;

    /// <summary>最近一次收尾摘要（未收尾为 <c>null</c>）。</summary>
    public ProxyRecordingSummary? Summary => _summary;

    /// <summary>开启代理记录会话；已开启时幂等返回现有会话 ID，上次会话收尾后再次调用会开启新会话。</summary>
    /// <param name="name">会话名称（空则按时间自动命名）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<long> OpenSessionAsync(string? name, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_processing is not null)
            {
                return _sessionId;
            }

            Reset();
            return await CreateSessionAsync(name, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>收尾当前代理会话：刷盘、关闭会话并统计 HTTP 事务数；幂等（重复调用返回同一摘要）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<ProxyRecordingSummary> CompleteAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_summary is not null)
            {
                return _summary;
            }

            if (_processing is null || _sessionId <= 0)
            {
                _summary = new ProxyRecordingSummary(0, _connectionsOpened, _decrypted, 0, 0, 0, _http2Connections, _http2Exchanges, _webSocketMessages);
                return _summary;
            }

            var sessionId = _sessionId;
            await _store.FlushAsync(ct).ConfigureAwait(false);
            await _store.CompleteSessionAsync(sessionId, _packets, _bytes, ct).ConfigureAwait(false);
            var exchanges = await CountExchangesAsync(sessionId, ct).ConfigureAwait(false);
            _summary = new ProxyRecordingSummary(sessionId, _connectionsOpened, _decrypted, _packets, _bytes, exchanges, _http2Connections, _http2Exchanges, _webSocketMessages);
            _connections.Clear();
            _processing = null;
            _log.Write(new LogEntry(
                _clock.UtcNow,
                LogLevel.Info,
                Category,
                LogEvents.SessionLifecycle,
                $"代理会话关闭：{sessionId}，连接 {_connectionsOpened}（解密 {_decrypted}，HTTP/2 {_http2Connections}），包 {_packets}，HTTP 事务 {exchanges}（HTTP/2 实时解析 {_http2Exchanges}，WS 消息 {_webSocketMessages}）",
                SessionId: sessionId));
            return _summary;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask OnConnectionOpenedAsync(ProxyPlaintextConnection connection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_summary is not null || _connections.ContainsKey(connection.ConnectionId))
            {
                return;
            }

            if (_processing is null)
            {
                await CreateSessionAsync(null, ct).ConfigureAwait(false);
            }

            var clientPort = (ushort)(ClientPortBase + (_nextClientPort++ % ClientPortRange));
            var frames = new ProxyConnectionFrames(connection.Host, connection.Port, clientPort);
            _connections[connection.ConnectionId] = frames;
            try
            {
                await EmitAsync(frames.Handshake(Stamp(connection.OpenedAt)), ct).ConfigureAwait(false);
            }
            catch
            {
                _connections.Remove(connection.ConnectionId);
                throw;
            }

            _connectionsOpened++;
            if (connection.Decrypted)
            {
                _decrypted++;
            }

            if (connection.Http2)
            {
                _http2Connections++;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public ValueTask OnExchangesAsync(long connectionId, IReadOnlyList<Exchange> exchanges, CancellationToken ct)
    {
        _ = connectionId;
        return SubmitAsync(exchanges, ct);
    }

    /// <inheritdoc />
    public ValueTask SubmitAsync(IReadOnlyList<Exchange> exchanges, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(exchanges);
        _ = ct;
        if (exchanges.Count == 0 || _summary is not null)
        {
            return ValueTask.CompletedTask;
        }

        // 只做计数（事务正文已随合成帧落库，由查询层重组）；不阻塞代理转发。
        Interlocked.Add(ref _http2Exchanges, exchanges.Count);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask SubmitWebSocketMessagesAsync(long exchangeId, IReadOnlyList<WebSocketMessage> messages, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(messages);
        _ = exchangeId;
        _ = ct;
        if (messages.Count == 0 || _summary is not null)
        {
            return ValueTask.CompletedTask;
        }

        Interlocked.Add(ref _webSocketMessages, messages.Count);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public async ValueTask OnPlaintextAsync(long connectionId, PacketDirection direction, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        if (data.IsEmpty)
        {
            return;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_summary is not null || _processing is null || !_connections.TryGetValue(connectionId, out var frames) || frames.Closed)
            {
                return;
            }

            await EmitAsync(frames.Data(direction, data, Stamp(_clock.UtcNow)), ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask OnConnectionClosedAsync(long connectionId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_summary is not null || !_connections.TryGetValue(connectionId, out var frames) || frames.Closed)
            {
                return;
            }

            await EmitAsync(frames.Close(Stamp(_clock.UtcNow)), ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();

    private async Task<long> CreateSessionAsync(string? name, CancellationToken ct)
    {
        var sessionName = string.IsNullOrWhiteSpace(name)
            ? string.Create(CultureInfo.InvariantCulture, $"proxy-{_clock.UtcNow:yyyyMMdd-HHmmss}")
            : name.Trim();
        var sessionId = await _store.CreateSessionAsync(sessionName, CaptureMode.Proxy, CaptureSourceKind.Proxy, sourceFile: null, ct).ConfigureAwait(false);
        _sessionId = sessionId;
        _processing = new TrafficProcessingService(sessionId, _store, _pool, _pipeline, _flows, _sequencer, _log);
        _log.Write(new LogEntry(
            _clock.UtcNow,
            LogLevel.Info,
            Category,
            LogEvents.SessionLifecycle,
            $"代理会话开启：{sessionId}",
            SessionId: sessionId));
        return sessionId;
    }

    private async ValueTask EmitAsync(IReadOnlyList<RawPacket> frames, CancellationToken ct)
    {
        if (frames.Count == 0 || _processing is null)
        {
            return;
        }

        var batch = new RawPacket[frames.Count];
        long bytes = 0;
        for (var i = 0; i < frames.Count; i++)
        {
            batch[i] = frames[i] with { SourceSequence = _sourceSequence++ };
            bytes += batch[i].OriginalLength;
        }

        await _processing.IngestAsync(batch, ct).ConfigureAwait(false);
        _packets += batch.Length;
        _bytes += bytes;
    }

    private async Task<long> CountExchangesAsync(long sessionId, CancellationToken ct)
    {
        var query = new TrafficQueryService(_store, _pipeline);
        long count = 0;
        await foreach (var _ in query.QueryExchangesAsync(new ExchangeQuery(sessionId), ct).ConfigureAwait(false))
        {
            count++;
        }

        return count;
    }

    private DateTimeOffset Stamp(DateTimeOffset candidate)
    {
        var ticks = candidate.UtcTicks;
        if (ticks < _lastTimestampTicks)
        {
            ticks = _lastTimestampTicks;
        }

        _lastTimestampTicks = ticks;
        return new DateTimeOffset(ticks, TimeSpan.Zero);
    }

    private void Reset()
    {
        _connections.Clear();
        _sequencer = new CaptureSequencer();
        _processing = null;
        _summary = null;
        _sessionId = 0;
        _sourceSequence = 0;
        _lastTimestampTicks = 0;
        _packets = 0;
        _bytes = 0;
        _connectionsOpened = 0;
        _decrypted = 0;
        _http2Connections = 0;
        _http2Exchanges = 0;
        _webSocketMessages = 0;
        _nextClientPort = 0;
    }
}
