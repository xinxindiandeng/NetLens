namespace NetLens.Modules.Proxy;

using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 最小 HTTP 代理服务器：接受 HTTP 正向代理请求（绝对 URI 转发）、CONNECT 隧道与 SOCKS5（无认证 + CONNECT）。
/// 配置了证书颁发机构时，命中的 CONNECT 由 <see cref="MitmTlsAuthenticator"/> 做 TLS 解密并明文中继；
/// 客户端拒绝解密时（握手失败）把已读字节回放到原始隧道，不直接断连；不实现上游代理链。
/// </summary>
public sealed class HttpProxyServer : IProxyServer, IDisposable
{
    private const string Category = "NetLens.Modules.Proxy.HttpProxyServer";
    private const int MaxHeaderBytes = 16 * 1024;
    private const int RelayBufferBytes = 16 * 1024;

    private readonly ModuleLogContext _log;
    private readonly IClock _clock;
    private readonly MitmTlsAuthenticator? _mitm;
    private readonly ICertificateAuthority? _certificates;
    private readonly IProxyPlaintextSink? _plaintext;
    private readonly IProxyExchangeSink? _exchanges;
    private readonly IRewriteEngine? _rewrite;
    private readonly IRequestBlocker? _blocker;
    private readonly IWebHookDispatcher? _webHook;
    private readonly IAutomationGate? _automationGate;
    private readonly IProxyRuleGate? _ruleGate;
    private readonly IBreakpointController? _breakpoints;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<long, Task> _connections = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;
    private ProxyOptions _options = new();
    private int _state = (int)ProxyState.Stopped;
    private int _boundPort;
    private DateTimeOffset? _startedAt;
    private int _active;
    private long _accepted;
    private long _rejected;
    private long _nextConnectionId;
    private string? _warning;

    /// <summary>构造代理服务器。</summary>
    /// <param name="log">日志落点（可选）。</param>
    /// <param name="clock">时钟（可选）。</param>
    /// <param name="certificates">证书颁发机构（可选；为空时 HTTPS 解密不可用，CONNECT 仅透传）。</param>
    /// <param name="plaintext">明文观测接收器（可选；为空时不记录转发/解密后的明文，仅转发）。</param>
    /// <param name="exchanges">事务观测接收器（可选；与 MITM 内 HTTP/2 帧解析配合，为空时不实时解析 HTTP/2 帧）。</param>
    /// <param name="rewrite">重写引擎（可选；非空时明文 HTTP 转发请求先按已启用规则改写请求头）。</param>
    /// <param name="blocker">直接回包器（可选；非空时命中 <c>mock-response</c> 规则直接回包，不建上游连接）。</param>
    /// <param name="webHook">WebHook 分发器（可选；非空且持有请求域接管权时，明文 HTTP 转发前先调用外部决策 <c>DecideAsync</c>）。</param>
    /// <param name="automationGate">自动化互斥门（可选；与 <paramref name="webHook"/> 配对判断请求域是否已由 WebHook 接管）。</param>
    /// <param name="ruleGate">转发侧规则闸（可选；非空时转发 / CONNECT 前评估 <c>redirect</c> 连接目标改写与 <c>breakpoint</c> 断点暂停）。</param>
    /// <param name="breakpoints">断点控制器（可选；与 <paramref name="ruleGate"/> 配对，命中断点时暂停等待放行 / 中止 / 超时）。</param>
    public HttpProxyServer(
        ILogSink? log = null,
        IClock? clock = null,
        ICertificateAuthority? certificates = null,
        IProxyPlaintextSink? plaintext = null,
        IProxyExchangeSink? exchanges = null,
        IRewriteEngine? rewrite = null,
        IRequestBlocker? blocker = null,
        IWebHookDispatcher? webHook = null,
        IAutomationGate? automationGate = null,
        IProxyRuleGate? ruleGate = null,
        IBreakpointController? breakpoints = null)
    {
        _log = new ModuleLogContext(log ?? NullLogSink.Instance, "M04", Category);
        _clock = clock ?? SystemClock.Instance;
        _mitm = certificates is null ? null : new MitmTlsAuthenticator(certificates, _log.Sink, _clock);
        _certificates = certificates;
        _plaintext = plaintext;
        _exchanges = exchanges;
        _rewrite = rewrite;
        _blocker = blocker;
        _webHook = webHook;
        _automationGate = automationGate;
        _ruleGate = ruleGate;
        _breakpoints = breakpoints;
    }

    /// <inheritdoc />
    public ProxyOptions Options => Volatile.Read(ref _options);

    /// <inheritdoc />
    public ProxyState State => (ProxyState)Volatile.Read(ref _state);

    /// <inheritdoc />
    public event Action<IPEndPoint>? ClientConnected;

    /// <inheritdoc />
    public event Action<string>? Error;

    /// <inheritdoc />
    public ProxyStatus Snapshot()
    {
        lock (_gate)
        {
            var state = State;
            return new ProxyStatus(
                state,
                state == ProxyState.Running,
                Volatile.Read(ref _options).ListenAddress,
                _boundPort > 0 ? _boundPort : Volatile.Read(ref _options).Port,
                Volatile.Read(ref _active),
                Interlocked.Read(ref _accepted),
                Interlocked.Read(ref _rejected),
                TlsInterceptionEnabled: state == ProxyState.Running
                    && _mitm is not null
                    && Volatile.Read(ref _options).EnableHttpsInterception,
                _startedAt,
                _warning);
        }
    }

    /// <inheritdoc />
    public async Task StartAsync(ProxyOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();
        await _lifecycle.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (State != ProxyState.Stopped)
            {
                throw new NetLensException(new ErrorInfo(
                    ErrorKind.Validation,
                    "proxy.already_running",
                    "代理服务器已在运行，请先停止后再启动。"));
            }

            var address = ResolveListenAddress(options);
            ValidateOptions(options);
            var listener = new TcpListener(address, options.Port);
            try
            {
                listener.Start(512);
            }
            catch (SocketException ex)
            {
                listener.Stop();
                throw new NetLensException(
                    new ErrorInfo(
                        ErrorKind.Network,
                        "proxy.bind_failed",
                        $"代理监听失败：{options.ListenAddress}:{options.Port}（{ex.SocketErrorCode}）。",
                        "检查端口是否被占用、监听地址是否属于本机，或改用其他端口。"),
                    ex);
            }

            var cts = new CancellationTokenSource();
            lock (_gate)
            {
                _listener = listener;
                _cts = cts;
                Volatile.Write(ref _options, options);
                _boundPort = ((IPEndPoint)listener.LocalEndpoint).Port;
                _startedAt = _clock.UtcNow;
                Interlocked.Exchange(ref _accepted, 0);
                Interlocked.Exchange(ref _rejected, 0);
                _warning = BuildWarning(options);
                Volatile.Write(ref _state, (int)ProxyState.Running);
            }

            _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, options, cts.Token), CancellationToken.None);
            WriteLog(LogLevel.Info, LogEvents.ProxyListenStateChanged, $"代理监听启动：{address}:{_boundPort}");
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken ct)
    {
        await _lifecycle.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            TcpListener? listener;
            CancellationTokenSource? cts;
            Task? loop;
            string endpoint;
            lock (_gate)
            {
                if (_listener is null)
                {
                    Volatile.Write(ref _state, (int)ProxyState.Stopped);
                    return;
                }

                Volatile.Write(ref _state, (int)ProxyState.Stopping);
                listener = _listener;
                cts = _cts;
                loop = _acceptLoop;
                _listener = null;
                _cts = null;
                _acceptLoop = null;
                endpoint = $"{Volatile.Read(ref _options).ListenAddress}:{_boundPort}";
            }

            cts?.Cancel();
            listener?.Stop();
            if (loop is not null)
            {
                try
                {
                    await loop.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // 停止流程触发的取消属预期。
                }
                catch (SocketException)
                {
                    // 监听关闭后 Accept 抛出；属预期。
                }
            }

            var pending = _connections.Values.ToArray();
            if (pending.Length > 0)
            {
                using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try
                {
                    await Task.WhenAll(pending).WaitAsync(grace.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // 连接未在宽限期内结束：放弃等待，不阻塞停止。
                }
                catch (Exception)
                {
                    // 单连接任务自身已隔离异常；此处仅防止停止流程被拖垮。
                }
            }

            cts?.Dispose();
            lock (_gate)
            {
                _startedAt = null;
                Interlocked.Exchange(ref _active, 0);
                _warning = null;
                Volatile.Write(ref _state, (int)ProxyState.Stopped);
            }

            WriteLog(LogLevel.Info, LogEvents.ProxyListenStateChanged, $"代理监听停止：{endpoint}");
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            StopAsync(CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            // 释放路径不抛出。
        }

        _mitm?.Dispose();
        _lifecycle.Dispose();
        GC.SuppressFinalize(this);
    }

    private static void ValidateOptions(ProxyOptions options)
    {
        if (options.Port is < 0 or > 65535)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "proxy.invalid_port",
                $"代理端口非法：{options.Port}（应在 0–65535）。"));
        }

        if ((options.Protocols & (ProxyProtocols.Http | ProxyProtocols.Socks5)) == 0)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Unsupported,
                "proxy.protocols_unsupported",
                "当前代理模块实现 HTTP 代理（含 CONNECT 透传）与 SOCKS5（无认证 + CONNECT）。",
                "请在 ProxyOptions.Protocols 中启用 Http 或 Socks5。"));
        }

        if (options.MaxConnections is < 1 or > 100000)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "proxy.invalid_max_connections",
                $"最大连接数非法：{options.MaxConnections}（应在 1–100000）。"));
        }

        if (options.ConnectTimeout <= TimeSpan.Zero || options.IdleTimeout <= TimeSpan.Zero)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "proxy.invalid_timeout",
                "连接超时与空闲超时必须大于 0。"));
        }

        if (!string.IsNullOrWhiteSpace(options.UpstreamProxy) && TryParseUpstream(options.UpstreamProxy) is null)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "proxy.invalid_upstream",
                $"上游代理地址非法：{options.UpstreamProxy}。",
                "请使用 socks5://[user:pass@]host:port 或 http://[user:pass@]host:port。"));
        }

        if (!string.IsNullOrEmpty(options.Socks5Username) && string.IsNullOrEmpty(options.Socks5Password))
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "proxy.invalid_socks5_auth",
                "SOCKS5 认证密码不能为空。",
                "设置 Socks5Username 时必须同时提供 Socks5Password。"));
        }
    }

    private static IPAddress ResolveListenAddress(ProxyOptions options)
    {
        var text = string.IsNullOrWhiteSpace(options.ListenAddress) ? "127.0.0.1" : options.ListenAddress.Trim();
        if (string.Equals(text, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return IPAddress.Loopback;
        }

        if (!IPAddress.TryParse(text, out var address))
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "proxy.invalid_listen_address",
                $"监听地址非法：{options.ListenAddress}。",
                "请填 IP 地址（如 127.0.0.1 / 0.0.0.0）或 localhost。"));
        }

        return address;
    }

    private string? BuildWarning(ProxyOptions options)
    {
        var warnings = new List<string>();
        if (options.EnableHttpsInterception && _mitm is null)
        {
            warnings.Add("HTTPS 解密（MITM）不可用：未配置证书颁发机构，CONNECT 仅透传原始字节。");
        }

        return warnings.Count == 0 ? null : string.Join(" ", warnings);
    }

    private async Task AcceptLoopAsync(TcpListener listener, ProxyOptions options, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (SocketException ex)
            {
                RaiseError($"接受连接失败：{ex.SocketErrorCode}");
                WriteLog(LogLevel.Warn, LogEvents.ProxyConnectionAborted, $"接受连接失败：{ex.SocketErrorCode}");
                continue;
            }

            if (Interlocked.Increment(ref _active) > options.MaxConnections)
            {
                Interlocked.Decrement(ref _active);
                Interlocked.Increment(ref _rejected);
                client.Dispose();
                continue;
            }

            Interlocked.Increment(ref _accepted);
            if (client.Client.RemoteEndPoint is IPEndPoint remote)
            {
                RaiseClientConnected(remote);
            }

            var connectionId = Interlocked.Increment(ref _nextConnectionId);
            var task = HandleClientAsync(client, options, connectionId, ct);
            _connections[connectionId] = task;
            _ = task.ContinueWith(
                _ => RemoveConnection(connectionId),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private void RemoveConnection(long connectionId) => _connections.TryRemove(connectionId, out _);

    private async Task HandleClientAsync(TcpClient client, ProxyOptions options, long connectionId, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                (byte[] Buffer, int HeaderLength, int TotalLength)? header;
                using (var headerCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    headerCts.CancelAfter(options.IdleTimeout);
                    var first = new byte[1];
                    if (await stream.ReadAsync(first, headerCts.Token).ConfigureAwait(false) == 0)
                    {
                        return;
                    }

                    // SOCKS5 首字节固定为版本号 0x05，与 HTTP 请求方法首字母不同，可据此分流。
                    if (first[0] == 5 && (options.Protocols & ProxyProtocols.Socks5) != 0)
                    {
                        await HandleSocks5Async(client, stream, options, connectionId, headerCts.Token).ConfigureAwait(false);
                        return;
                    }

                    header = await ReadHeaderAsync(stream, first, headerCts.Token).ConfigureAwait(false);
                }

                if (header is null)
                {
                    return;
                }

                var (buffer, headerLength, totalLength) = header.Value;
                if (!TryParseRequestHeader(buffer.AsSpan(0, headerLength), out var method, out var target))
                {
                    WriteLog(LogLevel.Debug, LogEvents.ProxyProtocolError, "代理协议错误：请求行不合法。");
                    await TryWriteErrorAsync(stream, 400, "Bad Request", ct).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(method, "CONNECT", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleConnectAsync(client, stream, buffer, headerLength, totalLength, target, options, connectionId, ct).ConfigureAwait(false);
                }
                else if (IsForwardMethod(method))
                {
                    await HandleForwardAsync(client, stream, buffer, headerLength, totalLength, target, options, connectionId, ct).ConfigureAwait(false);
                }
                else
                {
                    WriteLog(LogLevel.Debug, LogEvents.ProxyProtocolError, "代理协议错误：不支持的请求方法。");
                    await TryWriteErrorAsync(stream, 405, "Method Not Allowed", ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // 服务器停止触发的取消属预期。
            }
            catch (IOException) when (ct.IsCancellationRequested)
            {
                // 服务器停止触发的连接中断属预期。
            }
            catch (Exception ex)
            {
                WriteLog(LogLevel.Warn, LogEvents.ProxyConnectionAborted, $"代理连接异常断开：{ex.GetType().Name}");
                RaiseError($"连接异常：{ex.GetType().Name}");
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }
    }

    private async Task HandleConnectAsync(
        TcpClient client,
        NetworkStream clientStream,
        byte[] buffer,
        int headerLength,
        int totalLength,
        string target,
        ProxyOptions options,
        long connectionId,
        CancellationToken ct)
    {
        if (!TryParseHostPort(target, defaultPort: 0, out var host, out var port))
        {
            WriteLog(LogLevel.Debug, LogEvents.ProxyProtocolError, "代理协议错误：CONNECT 目标不合法。");
            await TryWriteErrorAsync(clientStream, 400, "Bad Request", ct).ConfigureAwait(false);
            return;
        }

        // F252 连接目标改写：CONNECT 只评估 redirect（断点需要请求级规则，CONNECT 阶段只有主机名，不做暂停）。
        var connectHost = host;
        var originalPort = port > 0 ? port : 443;
        var connectPort = originalPort;
        var gate = await EvaluateRuleGateAsync(BuildConnectProbe(host, originalPort), ct).ConfigureAwait(false);
        if (gate.HasRedirect)
        {
            connectHost = gate.RedirectHost!;
            connectPort = gate.RedirectPort;
            WriteLog(LogLevel.Info, LogEvents.ProxyRuleRedirectApplied, $"连接目标改写（CONNECT）：{host}:{originalPort} → {connectHost}:{connectPort}");
        }

        using var upstream = await ConnectUpstreamAsync(connectHost, connectPort, options, ct).ConfigureAwait(false);
        if (upstream is null)
        {
            await TryWriteErrorAsync(clientStream, 502, "Bad Gateway", ct).ConfigureAwait(false);
            return;
        }

        // 客户端若在 200 之前已经写了后续字节，无法回放给 TLS 层，安全起见退回隧道透传。
        if (_mitm is not null && totalLength == headerLength && MitmTlsAuthenticator.ShouldIntercept(host, options))
        {
            await HandleMitmAsync(client, clientStream, upstream, connectionId, host, port, options, ct).ConfigureAwait(false);
            return;
        }

        await clientStream.WriteAsync("HTTP/1.1 200 Connection Established\r\n\r\n"u8.ToArray(), ct).ConfigureAwait(false);
        await clientStream.FlushAsync(ct).ConfigureAwait(false);
        var upstreamStream = upstream.GetStream();
        if (totalLength > headerLength)
        {
            await upstreamStream.WriteAsync(buffer.AsMemory(headerLength, totalLength - headerLength), ct).ConfigureAwait(false);
            await upstreamStream.FlushAsync(ct).ConfigureAwait(false);
        }

        await RelayBothAsync(client, upstream, options.IdleTimeout, ct).ConfigureAwait(false);
    }

    /// <summary>按规则闸评估明文请求头；无规则闸、解析失败或评估异常一律返回 <see cref="ProxyInterception.None"/>（fail-open）。</summary>
    private async ValueTask<ProxyInterception> EvaluateRuleGateAsync(ReadOnlyMemory<byte> head, CancellationToken ct)
    {
        if (_ruleGate is null)
        {
            return ProxyInterception.None;
        }

        var request = ProxyRewriteBridge.ParseRequest(head);
        return request is null ? ProxyInterception.None : await EvaluateRuleGateAsync(request, ct).ConfigureAwait(false);
    }

    private async ValueTask<ProxyInterception> EvaluateRuleGateAsync(HttpRequestData request, CancellationToken ct)
    {
        if (_ruleGate is null)
        {
            return ProxyInterception.None;
        }

        try
        {
            return await _ruleGate.EvaluateAsync(new HttpExchangeContext(null, null, null, request), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WriteLog(LogLevel.Debug, LogEvents.ProxyRuleRewriteSkipped, $"转发侧规则闸评估失败（{ex.GetType().Name}），已原样转发。");
            return ProxyInterception.None;
        }
    }

    /// <summary>构造 CONNECT 阶段的合成请求（scheme 固定 https，Host 带端口），供 redirect 规则匹配。</summary>
    private HttpRequestData BuildConnectProbe(string host, int port) =>
        new("CONNECT", "https", $"{host}:{port}", "/", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, _clock.UtcNow);

    /// <summary>
    /// 命中断点时暂停等待：放行返回 <c>Aborted=false</c>（可带改写后的新请求头）；中止返回 <c>Aborted=true</c>（403 由调用方回写，
    /// 以便分帧中继先停掉响应方向再写）；等待失败（并发上限等）按超时处理，直接放行原请求。
    /// </summary>
    private async ValueTask<(bool Aborted, byte[]? Head)> WaitAtBreakpointAsync(
        BreakpointRequest pause,
        ReadOnlyMemory<byte> head,
        string host,
        int port,
        string? fallbackScheme,
        CancellationToken ct)
    {
        WriteLog(LogLevel.Info, LogEvents.ProxyBreakpointPaused, $"断点暂停：{pause.Summary}");
        BreakpointDecision decision;
        try
        {
            decision = await _breakpoints!.WaitAsync(pause, ct).ConfigureAwait(false);
        }
        catch (NetLensException ex)
        {
            WriteLog(LogLevel.Warn, LogEvents.RuleBreakpointTimeout, $"断点未能暂停（{ex.Code}），已直接转发：{pause.Summary}");
            return (false, null);
        }

        if (decision.Verdict == BreakpointVerdict.Abort)
        {
            WriteLog(LogLevel.Info, LogEvents.ProxyBreakpointPaused, $"断点中止：{host}:{port}");
            return (true, null);
        }

        if (decision.TimedOut)
        {
            WriteLog(LogLevel.Warn, LogEvents.RuleBreakpointTimeout, $"断点等待超时，已自动放行：{pause.Summary}");
            return (false, null);
        }

        if (decision.Edit is not { } edit)
        {
            WriteLog(LogLevel.Info, LogEvents.ProxyBreakpointPaused, $"断点放行（无修改）：{pause.Summary}");
            return (false, null);
        }

        var request = ProxyRewriteBridge.ParseRequest(head, host, fallbackScheme);
        if (request is null)
        {
            WriteLog(LogLevel.Info, LogEvents.ProxyBreakpointPaused, $"断点放行（请求头无法解析，按原请求转发）：{pause.Summary}");
            return (false, null);
        }

        var edited = ProxyRewriteBridge.ApplyBreakpointEdit(
            request,
            ReadOnlyMemory<byte>.Empty,
            edit,
            reason => WriteLog(LogLevel.Debug, LogEvents.ProxyRuleRewriteSkipped, $"断点修改已忽略：{reason}"));
        if (edited is null)
        {
            WriteLog(LogLevel.Info, LogEvents.ProxyBreakpointPaused, $"断点放行（修改不可应用，按原请求转发）：{pause.Summary}");
            return (false, null);
        }

        WriteLog(LogLevel.Info, LogEvents.ProxyBreakpointPaused, $"断点放行（已应用修改）：{pause.Summary}");
        return (false, edited);
    }

    /// <summary>CONNECT 的 MITM 分支：回 200 → 进入解密中继。</summary>
    private async Task HandleMitmAsync(
        TcpClient client,
        NetworkStream clientStream,
        TcpClient upstream,
        long connectionId,
        string host,
        int port,
        ProxyOptions options,
        CancellationToken ct)
    {
        await clientStream.WriteAsync("HTTP/1.1 200 Connection Established\r\n\r\n"u8.ToArray(), ct).ConfigureAwait(false);
        await clientStream.FlushAsync(ct).ConfigureAwait(false);
        await EstablishMitmAsync(client, clientStream, upstream, connectionId, host, port, options, ct).ConfigureAwait(false);
    }

    /// <summary>尝试解密：客户端 TLS → 上游 TLS → 明文中继；客户端握手失败时把已读字节回放到原始隧道。</summary>
    private async Task EstablishMitmAsync(
        TcpClient client,
        Stream clientStream,
        TcpClient upstream,
        long connectionId,
        string host,
        int port,
        ProxyOptions options,
        CancellationToken ct)
    {
        var capture = new HandshakeCaptureStream(clientStream);
        using var clientSsl = await _mitm!.AuthenticateClientAsync(capture, host, ct).ConfigureAwait(false);
        if (clientSsl is null)
        {
            // 客户端拒绝解密（未信任根证书、证书固定等）：把已读到的握手字节按原始隧道转发，保住连通性。
            if (capture.Overflowed)
            {
                WriteLog(LogLevel.Warn, LogEvents.ProxyConnectionAborted, $"客户端 TLS 握手失败且已读字节超出回放上限，断开：{host}");
                return;
            }

            WriteLog(LogLevel.Warn, LogEvents.ProxyConnectionAborted, $"客户端 TLS 握手失败，降级为隧道透传：{host}");
            var raw = upstream.GetStream();
            if (!capture.Captured.IsEmpty)
            {
                await raw.WriteAsync(capture.Captured, ct).ConfigureAwait(false);
                await raw.FlushAsync(ct).ConfigureAwait(false);
            }

            await RelayBothAsync(client, upstream, options.IdleTimeout, ct).ConfigureAwait(false);
            return;
        }

        // ALPN 必须两端一致：客户端没协商出协议（老客户端）按 HTTP/1.1 处理，否则沿用它选中的协议。
        var clientProtocol = clientSsl.NegotiatedApplicationProtocol;
        // 老客户端不协商 ALPN 时按 HTTP/1.1 对齐，避免上游选到 http/1.1 后被误判为“ALPN 不一致”。
        var effectiveProtocol = clientProtocol == default ? SslApplicationProtocol.Http11 : clientProtocol;
        var upstreamProtocols = new[] { effectiveProtocol };
        Stream upstreamTls;
        try
        {
            upstreamTls = await MitmTlsAuthenticator.ConnectUpstreamTlsAsync(upstream.GetStream(), host, upstreamProtocols, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is AuthenticationException or IOException)
        {
            WriteLog(LogLevel.Warn, LogEvents.ProxyUpstreamConnectFailed, $"上游 TLS 握手失败：{host}（{ex.GetType().Name}）");
            RaiseError($"上游 TLS 握手失败：{host}");
            return;
        }

        using (upstreamTls)
        {
            // 上游不支持客户端选中的 ALPN（如要求 h2 但服务端只有 h1）时无法翻译，断开并提示。
            var upstreamProtocol = (upstreamTls as SslStream)?.NegotiatedApplicationProtocol ?? default;
            if (upstreamProtocol != default && upstreamProtocol != effectiveProtocol)
            {
                WriteLog(LogLevel.Warn, LogEvents.ProxyProtocolError, $"ALPN 不一致（客户端 {effectiveProtocol} / 上游 {upstreamProtocol}），断开：{host}");
                return;
            }

            var http2 = effectiveProtocol == SslApplicationProtocol.Http2;
            if (http2 && upstreamProtocol != SslApplicationProtocol.Http2)
            {
                // 客户端要求 h2 而上游未协商 h2：只读观测不做协议翻译，断开并提示。
                WriteLog(LogLevel.Warn, LogEvents.ProxyProtocolError, $"上游未协商 HTTP/2（客户端 h2 / 上游 {(upstreamProtocol == default ? "未协商 ALPN" : upstreamProtocol.ToString())}），断开：{host}");
                return;
            }

            if (http2 && _exchanges is not null)
            {
                await RelayHttp2ObservedAsync(
                    new ProxyPlaintextConnection(connectionId, host, port, Decrypted: true, _clock.UtcNow, Http2: true),
                    client,
                    clientSsl,
                    upstreamTls,
                    options,
                    ct).ConfigureAwait(false);
                return;
            }

            var webHookActive = _webHook is not null && _webHook.IsRunning;

            // F74：HTTPS 解密（HTTP/1.1）内请求同样接入外部决策闸；WebHook 未接管时不预读、零开销。
            var prelude = await GateDecryptedRequestAsync(clientSsl, host, port, options.IdleTimeout, ct).ConfigureAwait(false);
            if (prelude is null)
            {
                return;
            }

            // F251：有启用的断点规则时按请求分帧中继，keep-alive 上每个请求都能暂停（WebHook 接管该域时让位）。
            var webHookOwns = webHookActive && _automationGate is { Owner: AutomationDomain.WebHook };
            if (!webHookOwns && _breakpoints is not null && _ruleGate is not null && _ruleGate.HasBreakpointRules)
            {
                await RelayGatedAsync(
                    new ProxyPlaintextConnection(connectionId, host, port, Decrypted: true, _clock.UtcNow, Http2: http2),
                    clientSsl,
                    upstreamTls,
                    options,
                    prelude,
                    host,
                    port,
                    ct).ConfigureAwait(false);
                return;
            }

            if (_plaintext is null)
            {
                await ForwardPreludeAsync(upstreamTls, prelude, ct).ConfigureAwait(false);
                await RelayStreamsAsync(clientSsl, upstreamTls, options.IdleTimeout, ct).ConfigureAwait(false);
                return;
            }

            await RelayObservedAsync(
                new ProxyPlaintextConnection(connectionId, host, port, Decrypted: true, _clock.UtcNow, Http2: http2),
                clientSsl,
                upstreamTls,
                options,
                prelude,
                ct).ConfigureAwait(false);
        }
    }

    /// <summary>MITM 内 HTTP/2：明文照常落库，同时实时解析帧并把完成事务上报 <see cref="IProxyExchangeSink"/>。</summary>
    private async Task RelayHttp2ObservedAsync(
        ProxyPlaintextConnection connection,
        TcpClient client,
        Stream clientSsl,
        Stream upstreamTls,
        ProxyOptions options,
        CancellationToken ct)
    {
        if (_plaintext is not null)
        {
            // 明文落库登记失败不阻断转发与 HTTP/2 解析（只影响合成帧落库）。
            _ = await NotifyOpenedAsync(connection, ct).ConfigureAwait(false);
        }

        var codec = new Http2ClientCodec(new Http2CodecOptions(), BuildHttp2Connection(client, connection.Host, connection.Port));
        try
        {
            await ProxyPlaintextTap.RelayHttp2Async(
                clientSsl,
                upstreamTls,
                _plaintext,
                connection.ConnectionId,
                codec,
                _exchanges!,
                options.IdleTimeout,
                ex => WriteLog(LogLevel.Warn, LogEvents.ProxyConnectionAborted, $"HTTP/2 观测回调失败（连接 {connection.ConnectionId}）：{ex.GetType().Name}"),
                ct).ConfigureAwait(false);
            if (codec.Error is { Length: > 0 } error)
            {
                WriteLog(LogLevel.Warn, LogEvents.ProxyProtocolError, $"HTTP/2 帧解析中止（连接 {connection.ConnectionId}，已解析 {codec.Frames} 帧）：{error}");
            }
        }
        finally
        {
            await NotifyClosedAsync(connection.ConnectionId).ConfigureAwait(false);
        }
    }

    private static ConnectionInfo? BuildHttp2Connection(TcpClient client, string host, int port)
    {
        if (client.Client.RemoteEndPoint is IPEndPoint remote && IPAddress.TryParse(host, out var server))
        {
            return new ConnectionInfo(new Endpoint(remote.Address, remote.Port), new Endpoint(server, port));
        }

        return null;
    }

    private async Task RelayObservedAsync(
        ProxyPlaintextConnection connection,
        Stream clientSsl,
        Stream upstreamTls,
        ProxyOptions options,
        ReadOnlyMemory<byte> prelude,
        CancellationToken ct)
    {
        if (!await NotifyOpenedAsync(connection, ct).ConfigureAwait(false))
        {
            await ForwardPreludeAsync(upstreamTls, prelude, ct).ConfigureAwait(false);
            await RelayStreamsAsync(clientSsl, upstreamTls, options.IdleTimeout, ct).ConfigureAwait(false);
            return;
        }

        try
        {
            // 决策闸预读的首个请求头先按原序上报明文（会话里不丢首包），再写往上游。
            if (!prelude.IsEmpty)
            {
                await ProxyPlaintextTap.ReportAsync(
                    _plaintext!,
                    connection.ConnectionId,
                    PacketDirection.Outbound,
                    prelude,
                    ex => WriteLog(LogLevel.Warn, LogEvents.ProxyConnectionAborted, $"明文观测回调失败（连接 {connection.ConnectionId}）：{ex.GetType().Name}"),
                    ct).ConfigureAwait(false);
                await ForwardPreludeAsync(upstreamTls, prelude, ct).ConfigureAwait(false);
            }

            await ProxyPlaintextTap.RelayTlsAsync(
                clientSsl,
                upstreamTls,
                _plaintext!,
                connection.ConnectionId,
                options.IdleTimeout,
                ex => WriteLog(LogLevel.Warn, LogEvents.ProxyConnectionAborted, $"明文观测回调失败（连接 {connection.ConnectionId}）：{ex.GetType().Name}"),
                ct).ConfigureAwait(false);
        }
        finally
        {
            await NotifyClosedAsync(connection.ConnectionId).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// F251：解密后的 HTTP/1.1 按请求分帧中继（<see cref="Http11GatedRelay"/>），每个请求写上游前都过断点闸；
    /// 明文观测沿用同一连接编号（预读前缀作为首请求已读字节交给中继上报，会话里不丢首包）。
    /// </summary>
    private async Task RelayGatedAsync(
        ProxyPlaintextConnection connection,
        Stream clientSsl,
        Stream upstreamTls,
        ProxyOptions options,
        ReadOnlyMemory<byte> prelude,
        string host,
        int port,
        CancellationToken ct)
    {
        var observed = _plaintext is not null && await NotifyOpenedAsync(connection, ct).ConfigureAwait(false);
        try
        {
            await Http11GatedRelay.RelayAsync(
                clientSsl,
                upstreamTls,
                observed ? _plaintext : null,
                connection.ConnectionId,
                options.IdleTimeout,
                prelude,
                (head, token) => EvaluateDecryptedBreakpointAsync(head, host, port, token),
                (stream, token) => TryWriteErrorAsync(stream, 403, "Forbidden", token),
                ex => WriteLog(LogLevel.Warn, LogEvents.ProxyConnectionAborted, $"明文观测回调失败（连接 {connection.ConnectionId}）：{ex.GetType().Name}"),
                ct).ConfigureAwait(false);
        }
        finally
        {
            if (observed)
            {
                await NotifyClosedAsync(connection.ConnectionId).ConfigureAwait(false);
            }
        }
    }

    /// <summary>解密分支的逐请求断点闸：origin-form 请求行按 CONNECT 主机与 https 补全后匹配规则。</summary>
    private async ValueTask<Http11GateOutcome> EvaluateDecryptedBreakpointAsync(
        ReadOnlyMemory<byte> head,
        string host,
        int port,
        CancellationToken ct)
    {
        var request = ProxyRewriteBridge.ParseRequest(head, host, Uri.UriSchemeHttps);
        if (request is null)
        {
            return Http11GateOutcome.Continue;
        }

        // 连接已按 CONNECT 目标建立：解密分支只做断点暂停，重定向由 CONNECT 与明文转发分支处理。
        var gate = await EvaluateRuleGateAsync(request, ct).ConfigureAwait(false);
        if (!gate.HasPause)
        {
            return Http11GateOutcome.Continue;
        }

        var (aborted, editedHead) = await WaitAtBreakpointAsync(
            gate.Pause!, head, host, port, Uri.UriSchemeHttps, ct).ConfigureAwait(false);
        if (aborted)
        {
            return Http11GateOutcome.AbortRequest;
        }

        return editedHead is null ? Http11GateOutcome.Continue : new Http11GateOutcome(false, editedHead);
    }
    /// <summary>
    /// F74：HTTPS 解密（HTTP/1.1）首个请求接入外部决策闸——WebHook 接管请求域且运行中时预读请求头交给
    /// <see cref="ProxyRewriteBridge.TryDecideWebHookAsync"/>；外部拒绝时回 403 并返回 <c>null</c>（连接结束），
    /// 其余情况返回已预读字节（调用方原序写往上游，分帧中继把它当作首个请求的已读前缀）；未接管时返回空数组且不预读（零开销）。
    /// 内置断点不在此处：由 <see cref="Http11GatedRelay"/> 按请求逐个暂停（keep-alive 全量覆盖）。
    /// </summary>
    private async Task<byte[]?> GateDecryptedRequestAsync(Stream client, string host, int port, TimeSpan idleTimeout, CancellationToken ct)
    {
        var webHookGate = _webHook is not null
            && _automationGate is not null
            && _automationGate.Owner == AutomationDomain.WebHook
            && _webHook.IsRunning;
        // F251 断点由分帧中继逐个请求评估（见 RelayGatedAsync），本闸只负责 WebHook 决策，未接管时不预读。
        if (!webHookGate)
        {
            return Array.Empty<byte>();
        }

        var head = await ReadRequestHeadAsync(client, idleTimeout, ct).ConfigureAwait(false);
        if (head.Length == 0)
        {
            return head;
        }

        var verdict = await ProxyRewriteBridge.TryDecideWebHookAsync(
            _webHook!,
            _automationGate!,
            ToAbsoluteRequestHead(head, host, port),
            reason => WriteLog(LogLevel.Warn, LogEvents.RuleWebHookFallback, $"HTTPS 解密决策跳过：{reason}"),
            ct).ConfigureAwait(false);

        if (verdict == WebHookGateVerdict.Denied)
        {
            WriteLog(LogLevel.Info, LogEvents.WebHookDecisionApplied, $"WebHook 外部决策拒绝，已阻断（HTTPS 解密）：{host}:{port}");
            await TryWriteErrorAsync(client, 403, "Forbidden", ct).ConfigureAwait(false);
            return null;
        }

        if (verdict == WebHookGateVerdict.Allowed)
        {
            WriteLog(LogLevel.Info, LogEvents.WebHookDecisionApplied, $"WebHook 外部决策放行（HTTPS 解密，内置规则让位）：{host}:{port}");
        }

        return head;
    }

    /// <summary>
    /// 读解密后的首个请求头（读到结尾空行、<see cref="MaxHeaderBytes"/> 上限、空闲超时或对端关闭为止），
    /// 返回已读字节；读不到返回空数组（fail-open，交给中继继续处理）。
    /// </summary>
    private static async Task<byte[]> ReadRequestHeadAsync(Stream client, TimeSpan idleTimeout, CancellationToken ct)
    {
        var buffer = new byte[MaxHeaderBytes];
        var filled = 0;
        while (filled < buffer.Length)
        {
            int read;
            using (var idle = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                idle.CancelAfter(idleTimeout);
                try
                {
                    read = await client.ReadAsync(buffer.AsMemory(filled), idle.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    break;
                }
            }

            if (read == 0)
            {
                break;
            }

            filled += read;
            if (HasHeaderEnd(buffer.AsSpan(0, filled)))
            {
                break;
            }
        }

        return filled == 0 ? Array.Empty<byte>() : buffer[..filled];
    }

    // 是否已出现请求头结尾空行（\r\n\r\n）。
    private static bool HasHeaderEnd(ReadOnlySpan<byte> data)
    {
        for (var i = 3; i < data.Length; i++)
        {
            if (data[i - 3] == (byte)'\r' && data[i - 2] == (byte)'\n'
                && data[i - 1] == (byte)'\r' && data[i] == (byte)'\n')
            {
                return true;
            }
        }

        return false;
    }

    // 解密流内请求行是 origin-form（/path）：决策闸需要绝对 URL，这里补全为 https://host[:port]/path（只用于决策，不改转发字节）。
    private static byte[] ToAbsoluteRequestHead(byte[] head, string host, int port)
    {
        var lineEnd = head.AsSpan().IndexOf("\r\n"u8);
        if (lineEnd <= 0)
        {
            return head;
        }

        var parts = Encoding.ASCII.GetString(head, 0, lineEnd).Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !parts[1].StartsWith('/'))
        {
            return head;
        }

        var authority = port == 443 ? host : $"{host}:{port}";
        var prefix = Encoding.ASCII.GetBytes($"{parts[0]} https://{authority}{parts[1]} {parts[2]}\r\n");
        var result = new byte[prefix.Length + head.Length - lineEnd - 2];
        prefix.CopyTo(result, 0);
        head.AsSpan(lineEnd + 2).CopyTo(result.AsSpan(prefix.Length));
        return result;
    }

    private static async Task ForwardPreludeAsync(Stream upstream, ReadOnlyMemory<byte> prelude, CancellationToken ct)
    {
        if (prelude.IsEmpty)
        {
            return;
        }

        await upstream.WriteAsync(prelude, ct).ConfigureAwait(false);
        await upstream.FlushAsync(ct).ConfigureAwait(false);
    }

    private async Task HandleForwardAsync(
        TcpClient client,
        NetworkStream clientStream,
        byte[] buffer,
        int headerLength,
        int totalLength,
        string target,
        ProxyOptions options,
        long connectionId,
        CancellationToken ct)
    {
        if (!TryResolveForwardTarget(target, buffer.AsSpan(0, headerLength), out var host, out var port))
        {
            WriteLog(LogLevel.Debug, LogEvents.ProxyProtocolError, "代理协议错误：转发目标不合法或不是 http:// 绝对地址。");
            await TryWriteErrorAsync(clientStream, 400, "Bad Request", ct).ConfigureAwait(false);
            return;
        }

        // 手机配对：代理自身响应 netlens.lan（根证书下载页 + PEM），不走上游。
        if (string.Equals(host, "netlens.lan", StringComparison.OrdinalIgnoreCase))
        {
            await ServePairingAsync(clientStream, target, ct).ConfigureAwait(false);
            return;
        }

        // F74 WebHook 外部决策：WebHook 接管请求域且运行中时，先由外部决定放行 / 拒绝；回落（Fallback）继续走下方内置规则。
        var webHookVerdict = WebHookGateVerdict.PassThrough;
        if (_webHook is not null && _automationGate is not null)
        {
            webHookVerdict = await ProxyRewriteBridge.TryDecideWebHookAsync(
                _webHook,
                _automationGate,
                buffer.AsMemory(0, headerLength),
                warn: null,
                ct).ConfigureAwait(false);
            if (webHookVerdict == WebHookGateVerdict.Denied)
            {
                WriteLog(LogLevel.Info, LogEvents.WebHookDecisionApplied, $"WebHook 外部决策拒绝，已阻断：{host}:{port}");
                await TryWriteErrorAsync(clientStream, 403, "Forbidden", ct).ConfigureAwait(false);
                return;
            }

            if (webHookVerdict == WebHookGateVerdict.Allowed)
            {
                // WebHook 接管请求域：内置拦截（mock-response）与重写规则在该域让位（F270）。
                WriteLog(LogLevel.Info, LogEvents.WebHookDecisionApplied, $"WebHook 外部决策放行（内置规则让位）：{host}:{port}");
            }
        }

        // F251 / F252：转发侧规则闸——先定连接目标改写（redirect），再按断点规则暂停等待放行。
        // WebHook 接管请求域时内置规则让位（F270），闸门与改写 / 直接回包保持同一让位口径。
        var gate = webHookVerdict == WebHookGateVerdict.Allowed
            ? ProxyInterception.None
            : await EvaluateRuleGateAsync(buffer.AsMemory(0, headerLength), ct).ConfigureAwait(false);
        var connectHost = gate.HasRedirect ? gate.RedirectHost! : host;
        var connectPort = gate.HasRedirect ? gate.RedirectPort : port;
        if (gate.HasRedirect)
        {
            WriteLog(LogLevel.Info, LogEvents.ProxyRuleRedirectApplied, $"连接目标改写：{host}:{port} → {connectHost}:{connectPort}");
        }

        if (gate.HasPause && _breakpoints is not null)
        {
            var (aborted, editedHead) = await WaitAtBreakpointAsync(
                gate.Pause!, buffer.AsMemory(0, headerLength), host, port, fallbackScheme: null, ct).ConfigureAwait(false);
            if (aborted)
            {
                await TryWriteErrorAsync(clientStream, 403, "Forbidden", ct).ConfigureAwait(false);
                return;
            }

            if (editedHead is { } newHead)
            {
                // 已读到的正文前缀原样接在新请求头之后。
                var tail = buffer.AsSpan(headerLength, totalLength - headerLength);
                var combined = new byte[newHead.Length + tail.Length];
                newHead.CopyTo(combined, 0);
                tail.CopyTo(combined.AsSpan(newHead.Length));
                buffer = combined;
                totalLength = combined.Length;
                headerLength = newHead.Length;
            }
        }

        // F256 回复器 / F251 拦截：命中 mock-response 规则直接回包，不建上游连接（未命中或异常照旧转发）。
        if (webHookVerdict != WebHookGateVerdict.Allowed && _blocker is not null)
        {
            var served = await ProxyRewriteBridge.TryServeMockResponseAsync(
                _blocker,
                buffer.AsMemory(0, headerLength),
                clientStream,
                reason => WriteLog(LogLevel.Warn, LogEvents.ProxyRuleRewriteSkipped, $"规则直接回包已跳过：{reason}"),
                ct).ConfigureAwait(false);
            if (served)
            {
                WriteLog(LogLevel.Info, LogEvents.ProxyRuleMockServed, $"规则直接回包：{host}:{port}");
                return;
            }
        }

        using var upstream = await ConnectUpstreamAsync(connectHost, connectPort, options, ct).ConfigureAwait(false);
        if (upstream is null)
        {
            await TryWriteErrorAsync(clientStream, 502, "Bad Gateway", ct).ConfigureAwait(false);
            return;
        }

        // P4 规则在转发侧生效：仅明文 HTTP、同主机、不改正文（跨主机或改正文会让已建立的连接与流式正文不一致，直接跳过）。
        if (webHookVerdict != WebHookGateVerdict.Allowed && _rewrite is not null)
        {
            var rewritten = await ProxyRewriteBridge.TryRewriteAsync(
                _rewrite,
                buffer.AsMemory(0, headerLength),
                buffer.AsMemory(headerLength, totalLength - headerLength),
                reason => WriteLog(LogLevel.Debug, LogEvents.ProxyRuleRewriteSkipped, $"转发侧规则改写已跳过：{reason}"),
                ct).ConfigureAwait(false);
            if (rewritten is not null)
            {
                buffer = rewritten;
                totalLength = rewritten.Length;
            }
        }

        var upstreamStream = upstream.GetStream();
        var plaintextConnection = _plaintext is null ? null : new ProxyPlaintextConnection(connectionId, host, port, Decrypted: false, _clock.UtcNow);
        var observed = plaintextConnection is not null && await NotifyOpenedAsync(plaintextConnection, ct).ConfigureAwait(false);
        try
        {
            if (observed)
            {
                await ProxyPlaintextTap.ReportAsync(_plaintext!, connectionId, PacketDirection.Outbound, buffer.AsMemory(0, totalLength), null, ct).ConfigureAwait(false);
            }

            await upstreamStream.WriteAsync(buffer.AsMemory(0, totalLength), ct).ConfigureAwait(false);
            await upstreamStream.FlushAsync(ct).ConfigureAwait(false);
            await RelayForwardedResponseAsync(client, upstream, buffer.AsMemory(0, totalLength), observed, options, connectionId, ct).ConfigureAwait(false);
        }
        finally
        {
            if (observed)
            {
                await NotifyClosedAsync(connectionId).ConfigureAwait(false);
            }
        }
    }

    /// <summary>转发响应：先按响应阶段规则改写响应头（fail-open），写下游后继续双向中继。</summary>
    private async Task RelayForwardedResponseAsync(
        TcpClient client,
        TcpClient upstream,
        ReadOnlyMemory<byte> requestBytes,
        bool observed,
        ProxyOptions options,
        long connectionId,
        CancellationToken ct)
    {
        if (_rewrite is not null)
        {
            var prefix = await ProxyRewriteBridge.ReadAndRewriteResponseAsync(
                _rewrite,
                requestBytes,
                upstream.GetStream(),
                options.IdleTimeout,
                reason => WriteLog(LogLevel.Debug, LogEvents.ProxyRuleRewriteSkipped, $"响应侧规则改写已跳过：{reason}"),
                ct).ConfigureAwait(false);
            if (prefix.Length > 0)
            {
                if (observed)
                {
                    await ProxyPlaintextTap.ReportAsync(_plaintext!, connectionId, PacketDirection.Inbound, prefix, null, ct).ConfigureAwait(false);
                }

                var clientStream = client.GetStream();
                await clientStream.WriteAsync(prefix, ct).ConfigureAwait(false);
                await clientStream.FlushAsync(ct).ConfigureAwait(false);
            }
        }

        if (observed)
        {
            await ProxyPlaintextTap.RelayTcpAsync(
                client,
                upstream,
                _plaintext!,
                connectionId,
                options.IdleTimeout,
                ex => WriteLog(LogLevel.Warn, LogEvents.ProxyConnectionAborted, $"明文观测回调失败（连接 {connectionId}）：{ex.GetType().Name}"),
                ct).ConfigureAwait(false);
            return;
        }

        await RelayBothAsync(client, upstream, options.IdleTimeout, ct).ConfigureAwait(false);
    }

    /// <summary>手机配对页：<c>http://netlens.lan/</c> 返回下载引导，<c>/ca.pem</c> 返回根证书。</summary>
    private async Task ServePairingAsync(NetworkStream stream, string target, CancellationToken ct)
    {
        if (_certificates is null)
        {
            await TryWriteErrorAsync(stream, 503, "Service Unavailable", ct).ConfigureAwait(false);
            return;
        }

        var root = await _certificates.EnsureRootAsync(ct).ConfigureAwait(false);
        var pem = root.ExportCertificatePem();
        var isPem = target.Split('?')[0].TrimEnd('/').EndsWith("/ca.pem", StringComparison.OrdinalIgnoreCase);
        var body = isPem
            ? pem
            : "<!doctype html><meta charset=\"utf-8\"><title>NetLens 配对</title>"
                + "<h3>NetLens 根证书</h3><p><a href=\"/ca.pem\">下载 ca.pem</a>，安装后在系统设置里信任该证书即可解密 HTTPS。</p>"
                + $"<p>SHA-1 指纹：{root.Thumbprint}</p>";
        var contentType = isPem ? "application/x-pem-file" : "text/html; charset=utf-8";
        var head = $"HTTP/1.1 200 OK\r\nContent-Type: {contentType}\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct).ConfigureAwait(false);
        await stream.WriteAsync(Encoding.UTF8.GetBytes(body), ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>SOCKS5（RFC 1928）最小实现：无认证 + CONNECT；命中解密规则时尝试 MITM，否则原始隧道透传。</summary>
    private async Task HandleSocks5Async(
        TcpClient client,
        NetworkStream stream,
        ProxyOptions options,
        long connectionId,
        CancellationToken ct)
    {
        using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        handshakeCts.CancelAfter(options.IdleTimeout);
        var token = handshakeCts.Token;

        // 版本字节（0x05）已在分流时读取，此处续读 NMETHODS 与方法列表。
        var methodCount = new byte[1];
        if (!await TryReadExactlyAsync(stream, methodCount, token).ConfigureAwait(false))
        {
            return;
        }

        var methods = new byte[methodCount[0]];
        if (!await TryReadExactlyAsync(stream, methods, token).ConfigureAwait(false))
        {
            return;
        }

        // 配置了账号时只接受 RFC 1929 用户名密码认证，否则接受无认证。
        var requireAuth = !string.IsNullOrEmpty(options.Socks5Username);
        var offered = requireAuth ? (byte)0x02 : (byte)0x00;
        if (Array.IndexOf(methods, offered) < 0)
        {
            await stream.WriteAsync(new byte[] { 0x05, 0xFF }, token).ConfigureAwait(false);
            await stream.FlushAsync(token).ConfigureAwait(false);
            WriteLog(
                LogLevel.Debug,
                LogEvents.ProxyProtocolError,
                requireAuth ? "SOCKS5 协议错误：客户端未提供用户名密码认证方法。" : "SOCKS5 协议错误：客户端未提供无认证方法。");
            return;
        }

        await stream.WriteAsync(new byte[] { 0x05, offered }, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);

        if (requireAuth && !await TryAuthenticateSocks5Async(stream, options, token).ConfigureAwait(false))
        {
            return;
        }

        var request = new byte[4];
        if (!await TryReadExactlyAsync(stream, request, token).ConfigureAwait(false))
        {
            return;
        }

        if (request[1] is not (0x01 or 0x03))
        {
            await WriteSocksReplyAsync(stream, 0x07, token).ConfigureAwait(false);
            WriteLog(LogLevel.Debug, LogEvents.ProxyProtocolError, $"SOCKS5 协议错误：不支持的命令 0x{request[1]:X2}。");
            return;
        }

        string host;
        switch (request[3])
        {
            case 0x01:
            {
                var address = new byte[4];
                if (!await TryReadExactlyAsync(stream, address, token).ConfigureAwait(false))
                {
                    return;
                }

                host = new IPAddress(address).ToString();
                break;
            }

            case 0x03:
            {
                var length = new byte[1];
                if (!await TryReadExactlyAsync(stream, length, token).ConfigureAwait(false))
                {
                    return;
                }

                var name = new byte[length[0]];
                if (!await TryReadExactlyAsync(stream, name, token).ConfigureAwait(false))
                {
                    return;
                }

                host = Encoding.ASCII.GetString(name);
                break;
            }

            case 0x04:
            {
                var address = new byte[16];
                if (!await TryReadExactlyAsync(stream, address, token).ConfigureAwait(false))
                {
                    return;
                }

                host = new IPAddress(address).ToString();
                break;
            }

            default:
                await WriteSocksReplyAsync(stream, 0x08, token).ConfigureAwait(false);
                WriteLog(LogLevel.Debug, LogEvents.ProxyProtocolError, $"SOCKS5 协议错误：不支持的地址类型 0x{request[3]:X2}。");
                return;
        }

        var portBytes = new byte[2];
        if (!await TryReadExactlyAsync(stream, portBytes, token).ConfigureAwait(false))
        {
            return;
        }

        var port = (portBytes[0] << 8) | portBytes[1];
        if (request[1] == 0x03)
        {
            // UDP ASSOCIATE：请求中的 DST 是客户端预期源地址（通常 0.0.0.0:0），忽略并另起 UDP 中继。
            await HandleSocks5UdpAssociateAsync(client, stream, options, ct).ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrWhiteSpace(host) || port == 0)
        {
            await WriteSocksReplyAsync(stream, 0x01, token).ConfigureAwait(false);
            return;
        }

        using var upstream = await ConnectUpstreamAsync(host, port, options, token).ConfigureAwait(false);
        if (upstream is null)
        {
            await WriteSocksReplyAsync(stream, 0x05, token).ConfigureAwait(false);
            return;
        }

        await WriteSocksReplyAsync(stream, 0x00, token).ConfigureAwait(false);

        // ponytail: 只在 443 端口尝试解密——SOCKS5 不带协议提示，其它端口可能是服务器先发言的协议，
        // 强行 TLS 握手会与客户端互相等待；非 TLS 流量由握手失败回放自动降级为原始隧道。
        if (_mitm is not null && port == 443 && MitmTlsAuthenticator.ShouldIntercept(host, options))
        {
            await EstablishMitmAsync(client, stream, upstream, connectionId, host, port, options, ct).ConfigureAwait(false);
            return;
        }

        await RelayBothAsync(client, upstream, options.IdleTimeout, ct).ConfigureAwait(false);
    }

    /// <summary>SOCKS5 UDP ASSOCIATE：TCP 控制连接保持会话，UDP 数据报带 SOCKS5 头进出转发。</summary>
    private async Task HandleSocks5UdpAssociateAsync(
        TcpClient client,
        NetworkStream control,
        ProxyOptions options,
        CancellationToken ct)
    {
        var listen = ResolveListenAddress(options);
        using var udp = new UdpClient(new IPEndPoint(listen, 0));
        var udpPort = ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
        var replyAddress = ((IPEndPoint)client.Client.LocalEndPoint!).Address;

        // 配置了上游 SOCKS5 时，UDP 也经上游中继转发，保持链路一致（数据报头原样透传）。
        TcpClient? upstreamControl = null;
        IPEndPoint? upstreamRelay = null;
        if (TryParseUpstream(options.UpstreamProxy) is { Scheme: "socks5" or "socks5h" } upstream)
        {
            (upstreamControl, upstreamRelay) = await OpenUpstreamUdpAssociateAsync(upstream, options, ct).ConfigureAwait(false);
            if (upstreamControl is null || upstreamRelay is null)
            {
                await WriteSocksReplyAsync(control, 0x01, ct).ConfigureAwait(false);
                return;
            }
        }

        using var upstreamDispose = upstreamControl;
        await WriteSocksReplyAsync(control, 0x00, new IPEndPoint(replyAddress, udpPort), ct).ConfigureAwait(false);

        using var relayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var controlWatch = WatchSocks5ControlAsync(control, relayCts);
        try
        {
            IPEndPoint? clientEndPoint = null;
            while (!relayCts.IsCancellationRequested)
            {
                UdpReceiveResult received;
                try
                {
                    received = await udp.ReceiveAsync(relayCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (SocketException)
                {
                    continue;
                }

                // 首个数据报的源地址即客户端；之后同源视为请求，其它源视为回包。
                clientEndPoint ??= received.RemoteEndPoint;
                if (received.RemoteEndPoint.Equals(clientEndPoint))
                {
                    if (upstreamRelay is not null)
                    {
                        // 上游中继自己解析目标，数据报（含 SOCKS5 头）原样转发。
                        try
                        {
                            await udp.SendAsync(received.Buffer, upstreamRelay, relayCts.Token).ConfigureAwait(false);
                        }
                        catch (SocketException ex)
                        {
                            WriteLog(LogLevel.Debug, LogEvents.ProxyProtocolError, $"UDP 上游转发失败：{upstreamRelay}（{ex.SocketErrorCode}）");
                        }

                        continue;
                    }

                    var (target, name) = ParseSocks5UdpTarget(received.Buffer, out var offset);
                    if (name is not null)
                    {
                        // ponytail: 域名按包解析、无缓存；UDP 域名目标较罕见，需要时再加解析缓存。
                        var addresses = await Dns.GetHostAddressesAsync(name, relayCts.Token).ConfigureAwait(false);
                        target = addresses.Length == 0 ? null : new IPEndPoint(addresses[0], BinaryPrimitives.ReadUInt16BigEndian(received.Buffer.AsSpan(5 + name.Length, 2)));
                        offset = 5 + name.Length + 2;
                    }

                    if (target is null)
                    {
                        continue;
                    }

                    try
                    {
                        await udp.SendAsync(received.Buffer.AsMemory(offset), target, relayCts.Token).ConfigureAwait(false);
                    }
                    catch (SocketException ex)
                    {
                        WriteLog(LogLevel.Debug, LogEvents.ProxyProtocolError, $"UDP 转发失败：{target}（{ex.SocketErrorCode}）");
                    }

                    continue;
                }

                // 目标/上游回包：上游链路原样透传（头已由上游写好），直连时套上 SOCKS5 UDP 头。
                if (upstreamRelay is not null)
                {
                    try
                    {
                        await udp.SendAsync(received.Buffer, clientEndPoint, relayCts.Token).ConfigureAwait(false);
                    }
                    catch (SocketException ex)
                    {
                        WriteLog(LogLevel.Debug, LogEvents.ProxyProtocolError, $"UDP 回包失败：{clientEndPoint}（{ex.SocketErrorCode}）");
                    }

                    continue;
                }

                var reply = new byte[22 + received.Buffer.Length];
                var headerLength = WriteSocks5UdpHeader(reply, received.RemoteEndPoint);
                received.Buffer.AsSpan().CopyTo(reply.AsSpan(headerLength));
                try
                {
                    await udp.SendAsync(reply.AsMemory(0, headerLength + received.Buffer.Length), clientEndPoint, relayCts.Token).ConfigureAwait(false);
                }
                catch (SocketException ex)
                {
                    WriteLog(LogLevel.Debug, LogEvents.ProxyProtocolError, $"UDP 回包失败：{clientEndPoint}（{ex.SocketErrorCode}）");
                }
            }
        }
        finally
        {
            await relayCts.CancelAsync().ConfigureAwait(false);
            await ObserveAsync(controlWatch).ConfigureAwait(false);
        }
    }

    /// <summary>解析 SOCKS5 UDP 请求头（RSV 0x0000 + FRAG 必须为 0）；域名目标返回待解析名称。</summary>
    private static (IPEndPoint? Target, string? NeedsResolve) ParseSocks5UdpTarget(byte[] datagram, out int offset)
    {
        // ponytail: 不支持分片（FRAG≠0 直接丢弃），当前客户端几乎不产生分片。
        if (datagram.Length < 4 || datagram[2] != 0x00)
        {
            offset = 0;
            return (null, null);
        }

        switch (datagram[3])
        {
            case 0x01 when datagram.Length >= 10:
                offset = 10;
                return (new IPEndPoint(new IPAddress(datagram.AsSpan(4, 4)), BinaryPrimitives.ReadUInt16BigEndian(datagram.AsSpan(8, 2))), null);
            case 0x04 when datagram.Length >= 22:
                offset = 22;
                return (new IPEndPoint(new IPAddress(datagram.AsSpan(4, 16)), BinaryPrimitives.ReadUInt16BigEndian(datagram.AsSpan(20, 2))), null);
            case 0x03 when datagram.Length >= 5 && datagram.Length >= 5 + datagram[4] + 2:
                offset = 5 + datagram[4] + 2;
                return (null, Encoding.ASCII.GetString(datagram, 5, datagram[4]));
            default:
                offset = 0;
                return (null, null);
        }
    }

    /// <summary>写 SOCKS5 UDP 头（RSV 0x0000 + FRAG 0x00 + 地址 + 端口），返回头长度。</summary>
    private static int WriteSocks5UdpHeader(Span<byte> destination, IPEndPoint endpoint)
    {
        destination[0] = 0x00;
        destination[1] = 0x00;
        destination[2] = 0x00;
        var address = endpoint.Address.IsIPv4MappedToIPv6 ? endpoint.Address.MapToIPv4() : endpoint.Address;
        var isV6 = address.AddressFamily == AddressFamily.InterNetworkV6;
        destination[3] = isV6 ? (byte)0x04 : (byte)0x01;
        address.GetAddressBytes().CopyTo(destination[4..]);
        var portOffset = isV6 ? 20 : 8;
        BinaryPrimitives.WriteUInt16BigEndian(destination[portOffset..], (ushort)endpoint.Port);
        return portOffset + 2;
    }

    /// <summary>监听 UDP ASSOCIATE 的控制连接：关闭或异常即取消 UDP 中继。</summary>
    private static Task WatchSocks5ControlAsync(NetworkStream control, CancellationTokenSource relayCts)
    {
        return Task.Run(
            async () =>
            {
                try
                {
                    var buffer = new byte[64];
                    while (await control.ReadAsync(buffer, relayCts.Token).ConfigureAwait(false) > 0)
                    {
                        // UDP 会话期间控制连接上的数据无意义，仅用于探测关闭。
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException or SocketException)
                {
                    // 控制连接关闭或取消属预期。
                }
                finally
                {
                    await relayCts.CancelAsync().ConfigureAwait(false);
                }
            },
            CancellationToken.None);
    }

    /// <summary>RFC 1929 用户名密码认证；失败时已写出失败应答，调用方直接断开。</summary>
    private async ValueTask<bool> TryAuthenticateSocks5Async(Stream stream, ProxyOptions options, CancellationToken ct)
    {
        var head = new byte[2];
        if (!await TryReadExactlyAsync(stream, head, ct).ConfigureAwait(false))
        {
            return false;
        }

        if (head[0] != 0x01)
        {
            await WriteSocksAuthReplyAsync(stream, 0x01, ct).ConfigureAwait(false);
            return false;
        }

        var username = new byte[head[1]];
        if (!await TryReadExactlyAsync(stream, username, ct).ConfigureAwait(false))
        {
            return false;
        }

        var length = new byte[1];
        if (!await TryReadExactlyAsync(stream, length, ct).ConfigureAwait(false))
        {
            return false;
        }

        var password = new byte[length[0]];
        if (!await TryReadExactlyAsync(stream, password, ct).ConfigureAwait(false))
        {
            return false;
        }

        // 定长比较，避免按字节提前返回泄露长度信息。
        var matched = CryptographicOperations.FixedTimeEquals(username, Encoding.UTF8.GetBytes(options.Socks5Username!))
            & CryptographicOperations.FixedTimeEquals(password, Encoding.UTF8.GetBytes(options.Socks5Password!));
        await WriteSocksAuthReplyAsync(stream, matched ? (byte)0x00 : (byte)0x01, ct).ConfigureAwait(false);
        if (!matched)
        {
            WriteLog(LogLevel.Debug, LogEvents.ProxyProtocolError, "SOCKS5 认证失败：用户名或密码不匹配。");
        }

        return matched;
    }

    /// <summary>写 RFC 1929 认证应答（版本固定 0x01）。</summary>
    private static async Task WriteSocksAuthReplyAsync(Stream stream, byte code, CancellationToken ct)
    {
        await stream.WriteAsync(new byte[] { 0x01, code }, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>写带 BND 地址的 SOCKS5 应答（UDP ASSOCIATE 回中继地址）。</summary>
    private static async Task WriteSocksReplyAsync(Stream stream, byte code, IPEndPoint bound, CancellationToken ct)
    {
        var address = bound.Address.IsIPv4MappedToIPv6 ? bound.Address.MapToIPv4() : bound.Address;
        var isV6 = address.AddressFamily == AddressFamily.InterNetworkV6;
        var reply = new byte[isV6 ? 22 : 10];
        reply[0] = 0x05;
        reply[1] = code;
        reply[2] = 0x00;
        reply[3] = isV6 ? (byte)0x04 : (byte)0x01;
        address.GetAddressBytes().CopyTo(reply.AsSpan(4));
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(isV6 ? 20 : 8), (ushort)bound.Port);
        await stream.WriteAsync(reply, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>写 SOCKS5 应答：BND 地址统一回 0.0.0.0:0（不暴露代理出口地址）。</summary>
    private static async Task WriteSocksReplyAsync(Stream stream, byte code, CancellationToken ct)
    {
        var reply = new byte[] { 0x05, code, 0x00, 0x01, 0, 0, 0, 0, 0, 0 };
        await stream.WriteAsync(reply, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async ValueTask<bool> TryReadExactlyAsync(Stream stream, Memory<byte> buffer, CancellationToken ct)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[total..], ct).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            total += read;
        }

        return true;
    }

    private async Task<bool> NotifyOpenedAsync(ProxyPlaintextConnection connection, CancellationToken ct)
    {
        if (_plaintext is null)
        {
            return false;
        }

        try
        {
            await _plaintext.OnConnectionOpenedAsync(connection, ct).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            WriteLog(LogLevel.Warn, LogEvents.ProxyConnectionAborted, $"明文观测登记失败（连接 {connection.ConnectionId}）：{ex.GetType().Name}");
            return false;
        }
    }

    private async Task NotifyClosedAsync(long connectionId)
    {
        if (_plaintext is null)
        {
            return;
        }

        try
        {
            await _plaintext.OnConnectionClosedAsync(connectionId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            WriteLog(LogLevel.Warn, LogEvents.ProxyConnectionAborted, $"明文观测收尾失败（连接 {connectionId}）：{ex.GetType().Name}");
        }
    }

    private async Task<TcpClient?> ConnectUpstreamAsync(string host, int port, ProxyOptions options, CancellationToken ct)
    {
        var upstream = TryParseUpstream(options.UpstreamProxy);
        var socks = upstream?.Scheme is "socks5" or "socks5h";
        var connectHost = upstream is null ? host : upstream.DnsSafeHost;
        var connectPort = upstream is null ? port : upstream.Port > 0 ? upstream.Port : socks ? 1080 : 8080;
        var client = new TcpClient();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(options.ConnectTimeout);
            await client.ConnectAsync(connectHost, connectPort, timeout.Token).ConfigureAwait(false);
            client.NoDelay = true;

            // 配置了上游代理时，在其上建立到目标的隧道（域名直传给上游，避免本地解析）。
            if (upstream is not null
                && !await (socks
                    ? NegotiateUpstreamSocks5Async(client.GetStream(), upstream, host, port, timeout.Token)
                    : NegotiateUpstreamHttpConnectAsync(client.GetStream(), upstream, host, port, timeout.Token)).ConfigureAwait(false))
            {
                client.Dispose();
                WriteLog(LogLevel.Warn, LogEvents.ProxyUpstreamConnectFailed, $"上游代理握手失败：{connectHost}:{connectPort}");
                RaiseError($"上游代理握手失败：{connectHost}:{connectPort}");
                return null;
            }

            return client;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            client.Dispose();
            WriteLog(LogLevel.Warn, LogEvents.ProxyUpstreamConnectFailed, $"上游连接超时：{connectHost}:{connectPort}");
            RaiseError($"上游连接超时：{connectHost}:{connectPort}");
            return null;
        }
        catch (SocketException ex)
        {
            client.Dispose();
            WriteLog(LogLevel.Warn, LogEvents.ProxyUpstreamConnectFailed, $"上游连接失败：{connectHost}:{connectPort}（{ex.SocketErrorCode}）");
            RaiseError($"上游连接失败：{connectHost}:{connectPort}");
            return null;
        }
        catch (ArgumentException)
        {
            client.Dispose();
            WriteLog(LogLevel.Warn, LogEvents.ProxyUpstreamConnectFailed, $"上游地址非法：{connectHost}:{connectPort}");
            RaiseError("上游地址非法。");
            return null;
        }
    }

    /// <summary>解析上游代理地址（仅支持 <c>socks5://</c> 与 <c>http://</c>）；非法返回 null。</summary>
    private static Uri? TryParseUpstream(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri)
            && (uri.Scheme is "socks5" or "socks5h" or "http")
            && !string.IsNullOrEmpty(uri.Host)
            ? uri
            : null;
    }

    /// <summary>经上游 HTTP 代理建立 CONNECT 隧道（可选 Basic 认证）；成功返回 true。</summary>
    private static async Task<bool> NegotiateUpstreamHttpConnectAsync(Stream stream, Uri upstream, string host, int port, CancellationToken ct)
    {
        var request = new StringBuilder()
            .Append("CONNECT ").Append(host).Append(':').Append(port).Append(" HTTP/1.1\r\n")
            .Append("Host: ").Append(host).Append(':').Append(port).Append("\r\n");
        if (!string.IsNullOrEmpty(upstream.UserInfo))
        {
            var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.UnescapeDataString(upstream.UserInfo)));
            request.Append("Proxy-Authorization: Basic ").Append(credentials).Append("\r\n");
        }

        request.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request.ToString()), ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        // 逐块读到响应头结束；上游在 200 之后不应提前发隧道数据（真发了就放弃，避免丢字节）。
        var buffer = new byte[1024];
        var head = new StringBuilder();
        var end = -1;
        while (end < 0)
        {
            var read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            head.Append(Encoding.ASCII.GetString(buffer, 0, read));
            end = head.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end < 0 && head.Length > 8192)
            {
                return false;
            }
        }

        if (head.Length > end + 4)
        {
            return false;
        }

        var statusLine = head.ToString(0, end).Split("\r\n", 2)[0].Split(' ');
        return statusLine.Length >= 2 && statusLine[1] == "200";
    }

    /// <summary>向上游 SOCKS5 建立 UDP ASSOCIATE，返回控制连接与上游中继地址；失败返回空。</summary>
    private async Task<(TcpClient? Control, IPEndPoint? Relay)> OpenUpstreamUdpAssociateAsync(Uri upstream, ProxyOptions options, CancellationToken ct)
    {
        var host = upstream.DnsSafeHost;
        var port = upstream.Port > 0 ? upstream.Port : 1080;
        var client = new TcpClient();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(options.ConnectTimeout);
            await client.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
            var stream = client.GetStream();
            if (!await NegotiateUpstreamAuthAsync(stream, upstream, timeout.Token).ConfigureAwait(false))
            {
                client.Dispose();
                return (null, null);
            }

            // DST 填 0.0.0.0:0，由上游分配中继端口。
            await stream.WriteAsync(new byte[] { 0x05, 0x03, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, timeout.Token).ConfigureAwait(false);
            await stream.FlushAsync(timeout.Token).ConfigureAwait(false);
            var head = new byte[4];
            if (!await TryReadExactlyAsync(stream, head, timeout.Token).ConfigureAwait(false) || head[0] != 0x05 || head[1] != 0x00)
            {
                client.Dispose();
                return (null, null);
            }

            IPAddress? address;
            if (head[3] == 0x03)
            {
                var length = new byte[1];
                if (!await TryReadExactlyAsync(stream, length, timeout.Token).ConfigureAwait(false))
                {
                    client.Dispose();
                    return (null, null);
                }

                var name = new byte[length[0]];
                if (!await TryReadExactlyAsync(stream, name, timeout.Token).ConfigureAwait(false))
                {
                    client.Dispose();
                    return (null, null);
                }

                var addresses = await Dns.GetHostAddressesAsync(Encoding.ASCII.GetString(name), timeout.Token).ConfigureAwait(false);
                address = addresses.Length == 0 ? null : addresses[0];
            }
            else if (head[3] is 0x01 or 0x04)
            {
                var addressBytes = new byte[head[3] == 0x01 ? 4 : 16];
                if (!await TryReadExactlyAsync(stream, addressBytes, timeout.Token).ConfigureAwait(false))
                {
                    client.Dispose();
                    return (null, null);
                }

                address = new IPAddress(addressBytes);
            }
            else
            {
                client.Dispose();
                return (null, null);
            }

            var portBytes = new byte[2];
            if (address is null || !await TryReadExactlyAsync(stream, portBytes, timeout.Token).ConfigureAwait(false))
            {
                client.Dispose();
                return (null, null);
            }

            // 上游回 0.0.0.0 时，按 RFC 用连接上游所用的地址替代。
            if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
            {
                address = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
            }

            return (client, new IPEndPoint(address, BinaryPrimitives.ReadUInt16BigEndian(portBytes)));
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or IOException or ArgumentException)
        {
            client.Dispose();
            WriteLog(LogLevel.Warn, LogEvents.ProxyUpstreamConnectFailed, $"上游 UDP 中继建立失败：{host}:{port}（{ex.GetType().Name}）");
            return (null, null);
        }
    }

    /// <summary>向上游 SOCKS5 代理做方法协商与可选用户名密码认证；成功返回 true。</summary>
    private static async Task<bool> NegotiateUpstreamAuthAsync(Stream stream, Uri upstream, CancellationToken ct)
    {
        var userInfo = upstream.UserInfo;
        var methods = string.IsNullOrEmpty(userInfo) ? new byte[] { 0x05, 0x01, 0x00 } : new byte[] { 0x05, 0x02, 0x00, 0x02 };
        await stream.WriteAsync(methods, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
        var choice = new byte[2];
        if (!await TryReadExactlyAsync(stream, choice, ct).ConfigureAwait(false) || choice[0] != 0x05 || choice[1] == 0xFF)
        {
            return false;
        }

        if (choice[1] != 0x02)
        {
            return true;
        }

        var parts = userInfo.Split(':', 2);
        var username = Encoding.UTF8.GetBytes(Uri.UnescapeDataString(parts[0]));
        var password = Encoding.UTF8.GetBytes(parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty);
        var auth = new byte[3 + username.Length + password.Length];
        auth[0] = 0x01;
        auth[1] = (byte)username.Length;
        username.CopyTo(auth.AsSpan(2));
        auth[2 + username.Length] = (byte)password.Length;
        password.CopyTo(auth.AsSpan(3 + username.Length));
        await stream.WriteAsync(auth, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
        var result = new byte[2];
        return await TryReadExactlyAsync(stream, result, ct).ConfigureAwait(false) && result[1] == 0x00;
    }

    /// <summary>向上游 SOCKS5 代理发起 CONNECT（域名直传，避免本地解析）；成功返回 true。</summary>
    private static async Task<bool> NegotiateUpstreamSocks5Async(Stream stream, Uri upstream, string host, int port, CancellationToken ct)
    {
        if (!await NegotiateUpstreamAuthAsync(stream, upstream, ct).ConfigureAwait(false))
        {
            return false;
        }

        var hostBytes = Encoding.ASCII.GetBytes(host);
        var request = new byte[7 + hostBytes.Length];
        request[0] = 0x05;
        request[1] = 0x01;
        request[2] = 0x00;
        request[3] = 0x03;
        request[4] = (byte)hostBytes.Length;
        hostBytes.CopyTo(request.AsSpan(5));
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(5 + hostBytes.Length), (ushort)port);
        await stream.WriteAsync(request, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        var head = new byte[4];
        if (!await TryReadExactlyAsync(stream, head, ct).ConfigureAwait(false) || head[0] != 0x05 || head[1] != 0x00)
        {
            return false;
        }

        // 跳过 BND 地址与端口。
        int skip;
        switch (head[3])
        {
            case 0x01:
                skip = 6;
                break;
            case 0x04:
                skip = 18;
                break;
            case 0x03:
            {
                var length = new byte[1];
                if (!await TryReadExactlyAsync(stream, length, ct).ConfigureAwait(false))
                {
                    return false;
                }

                skip = length[0] + 2;
                break;
            }

            default:
                return false;
        }

        return await TryReadExactlyAsync(stream, new byte[skip], ct).ConfigureAwait(false);
    }

    private static async Task<(byte[] Buffer, int HeaderLength, int TotalLength)?> ReadHeaderAsync(
        Stream stream,
        ReadOnlyMemory<byte> prefix,
        CancellationToken ct)
    {
        var buffer = new byte[MaxHeaderBytes];
        prefix.Span.CopyTo(buffer);
        var total = prefix.Length;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), ct).ConfigureAwait(false);
            if (read == 0)
            {
                return total > 0 ? (buffer, total, total) : null;
            }

            var searchFrom = Math.Max(0, total - 3);
            total += read;
            for (var i = searchFrom; i + 4 <= total; i++)
            {
                if (buffer[i] == 13 && buffer[i + 1] == 10 && buffer[i + 2] == 13 && buffer[i + 3] == 10)
                {
                    return (buffer, i + 4, total);
                }
            }
        }

        return null;
    }

    private static bool TryParseRequestHeader(ReadOnlySpan<byte> header, out string method, out string target)
    {
        method = string.Empty;
        target = string.Empty;
        var lineEnd = header.IndexOf("\r\n"u8);
        if (lineEnd <= 0)
        {
            return false;
        }

        var parts = Encoding.ASCII.GetString(header[..lineEnd]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || !parts[2].StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        method = parts[0];
        target = parts[1];
        return true;
    }

    private static bool IsForwardMethod(string method) =>
        method.Equals("GET", StringComparison.OrdinalIgnoreCase)
        || method.Equals("POST", StringComparison.OrdinalIgnoreCase)
        || method.Equals("PUT", StringComparison.OrdinalIgnoreCase)
        || method.Equals("DELETE", StringComparison.OrdinalIgnoreCase)
        || method.Equals("HEAD", StringComparison.OrdinalIgnoreCase)
        || method.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase)
        || method.Equals("PATCH", StringComparison.OrdinalIgnoreCase)
        || method.Equals("TRACE", StringComparison.OrdinalIgnoreCase);

    private static bool TryResolveForwardTarget(string target, ReadOnlySpan<byte> header, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
            {
                return false;
            }

            host = uri.Host.Trim('[', ']');
            port = uri.Port;
            return host.Length > 0 && port is > 0 and <= 65535;
        }

        if (!target.StartsWith('/'))
        {
            return false;
        }

        var text = Encoding.ASCII.GetString(header);
        foreach (var rawLine in text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase))
            {
                return TryParseHostPort(line[5..].Trim(), defaultPort: 80, out host, out port);
            }
        }

        return false;
    }

    private static bool TryParseHostPort(string text, int defaultPort, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        if (value.StartsWith('['))
        {
            var close = value.IndexOf(']');
            if (close < 0)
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
            if (colon >= 0 && value.IndexOf(':') == colon)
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

        if (host.Length == 0 || port is < 0 or > 65535)
        {
            return false;
        }

        return defaultPort != 0 || port != 0;
    }

    /// <summary>TLS 明文双向中继：任一方向结束即取消另一方向（TLS 下不做套接字半关闭）。</summary>
    private static async Task RelayStreamsAsync(Stream clientStream, Stream upstreamStream, TimeSpan idleTimeout, CancellationToken ct)
    {
        using var relayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var requestDirection = CopyAsync(clientStream, upstreamStream, idleTimeout, relayCts.Token);
        var responseDirection = CopyAsync(upstreamStream, clientStream, idleTimeout, relayCts.Token);
        await Task.WhenAny(requestDirection, responseDirection).ConfigureAwait(false);
        relayCts.Cancel();
        await ObserveAsync(requestDirection).ConfigureAwait(false);
        await ObserveAsync(responseDirection).ConfigureAwait(false);
    }

    private static async Task RelayBothAsync(TcpClient client, TcpClient upstream, TimeSpan idleTimeout, CancellationToken ct)
    {
        var clientStream = client.GetStream();
        var upstreamStream = upstream.GetStream();
        using var relayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var requestDirection = CopyAsync(clientStream, upstreamStream, idleTimeout, relayCts.Token);
        var responseDirection = CopyAsync(upstreamStream, clientStream, idleTimeout, relayCts.Token);

        var first = await Task.WhenAny(requestDirection, responseDirection).ConfigureAwait(false);
        if (ReferenceEquals(first, requestDirection))
        {
            // 客户端结束发送（如请求体写完半关闭）：通知上游，继续等待响应方向。
            ShutdownSend(upstream);
            await ObserveAsync(responseDirection).ConfigureAwait(false);
            ShutdownSend(client);
        }
        else
        {
            // 上游结束响应：通知客户端并收尾请求方向。
            ShutdownSend(client);
        }

        relayCts.Cancel();
        await ObserveAsync(requestDirection).ConfigureAwait(false);
        await ObserveAsync(responseDirection).ConfigureAwait(false);
    }

    internal static async Task CopyAsync(Stream source, Stream destination, TimeSpan idleTimeout, CancellationToken ct)
    {
        var buffer = new byte[RelayBufferBytes];
        while (true)
        {
            int read;
            using (var idle = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                idle.CancelAfter(idleTimeout);
                try
                {
                    read = await source.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    return;
                }
            }

            if (read == 0)
            {
                return;
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            await destination.FlushAsync(ct).ConfigureAwait(false);
        }
    }

    internal static async Task ObserveAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 连接收尾触发的取消属预期。
        }
        catch (IOException)
        {
            // 对端关闭导致的读写异常属预期。
        }
        catch (ObjectDisposedException)
        {
            // 连接已释放属预期。
        }
        catch (SocketException)
        {
            // 套接字关闭属预期。
        }
    }

    internal static void ShutdownSend(TcpClient client)
    {
        try
        {
            client.Client.Shutdown(SocketShutdown.Send);
        }
        catch (SocketException)
        {
            // 连接已断开：忽略。
        }
        catch (ObjectDisposedException)
        {
            // 连接已释放：忽略。
        }
    }

    /// <summary>
    /// 握手期读字节捕获流：把内层流读出的字节记录到内存（上限 64 KB），
    /// 供客户端 TLS 握手失败时按原始隧道回放；写操作全部委托内层流。
    /// </summary>
    private sealed class HandshakeCaptureStream : Stream
    {
        private const int MaxCaptureBytes = 64 * 1024;
        private readonly Stream _inner;
        private readonly ArrayBufferWriter<byte> _captured = new();

        public HandshakeCaptureStream(Stream inner)
        {
            ArgumentNullException.ThrowIfNull(inner);
            _inner = inner;
        }

        /// <summary>已读到的字节（握手失败时原样发给上游）。</summary>
        public ReadOnlyMemory<byte> Captured => _captured.WrittenMemory;

        /// <summary>是否超出捕获上限（超出则不尝试回放）。</summary>
        public bool Overflowed { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = _inner.Read(buffer, offset, count);
            Capture(buffer.AsSpan(offset, read));
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var read = await _inner.ReadAsync(buffer, ct).ConfigureAwait(false);
            Capture(buffer.Span[..read]);
            return read;
        }

        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            _inner.WriteAsync(buffer, offset, count, ct);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
            _inner.WriteAsync(buffer, ct);

        public override void Flush() => _inner.Flush();

        public override Task FlushAsync(CancellationToken ct) => _inner.FlushAsync(ct);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        private void Capture(ReadOnlySpan<byte> data)
        {
            if (Overflowed || data.IsEmpty)
            {
                return;
            }

            if (_captured.WrittenCount + data.Length > MaxCaptureBytes)
            {
                Overflowed = true;
                return;
            }

            _captured.Write(data);
        }
    }

    private static async Task TryWriteErrorAsync(Stream stream, int statusCode, string reason, CancellationToken ct)
    {
        try
        {
            var payload = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {statusCode} {reason}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(payload, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 错误响应写入被取消：连接已被对端关闭。
        }
        catch (IOException)
        {
            // 对端已断开：无需再写错误响应。
        }
    }

    private void RaiseClientConnected(IPEndPoint remote)
    {
        var handlers = ClientConnected;
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action<IPEndPoint>)handler)(remote);
            }
            catch (Exception)
            {
                // 订阅者异常不影响代理连接处理。
            }
        }
    }

    private void RaiseError(string message)
    {
        var handlers = Error;
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action<string>)handler)(message);
            }
            catch (Exception)
            {
                // 订阅者异常不影响代理连接处理。
            }
        }
    }

    private void WriteLog(LogLevel level, string eventId, string message) => _log.Log(level, eventId, message);
}
