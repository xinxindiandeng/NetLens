namespace NetLens.Modules.Proxy;

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 最小 HTTP 代理服务器：接受 HTTP 正向代理请求（绝对 URI 转发）与 CONNECT 隧道（原始字节透传）。
/// 不做 TLS 解密（<see cref="ProxyOptions.EnableHttpsInterception"/> 仅记录为降级提示），不实现 SOCKS5 与上游代理链。
/// </summary>
public sealed class HttpProxyServer : IProxyServer, IDisposable
{
    private const string Category = "NetLens.Modules.Proxy.HttpProxyServer";
    private const int MaxHeaderBytes = 16 * 1024;
    private const int RelayBufferBytes = 16 * 1024;

    private readonly ILogSink _log;
    private readonly IClock _clock;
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
    public HttpProxyServer(ILogSink? log = null, IClock? clock = null)
    {
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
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
                TlsInterceptionEnabled: false,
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

        if ((options.Protocols & ProxyProtocols.Http) == 0)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Unsupported,
                "proxy.protocols_unsupported",
                "当前代理模块仅实现 HTTP 代理（含 CONNECT 透传）与 SOCKS5 尚未实现。",
                "请在 ProxyOptions.Protocols 中启用 Http。"));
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

    private static string? BuildWarning(ProxyOptions options)
    {
        var warnings = new List<string>();
        if (options.EnableHttpsInterception)
        {
            warnings.Add("HTTPS 解密（MITM）未实现：CONNECT 仅透传原始字节，不解析 TLS 内容。");
        }

        if ((options.Protocols & ProxyProtocols.Socks5) != 0)
        {
            warnings.Add("SOCKS5 协议未实现：仅启用 HTTP 代理。");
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
            var task = HandleClientAsync(client, options, ct);
            _connections[connectionId] = task;
            _ = task.ContinueWith(
                _ => RemoveConnection(connectionId),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private void RemoveConnection(long connectionId) => _connections.TryRemove(connectionId, out _);

    private async Task HandleClientAsync(TcpClient client, ProxyOptions options, CancellationToken ct)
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
                    header = await ReadHeaderAsync(stream, headerCts.Token).ConfigureAwait(false);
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
                    await HandleConnectAsync(client, stream, buffer, headerLength, totalLength, target, options, ct).ConfigureAwait(false);
                }
                else if (IsForwardMethod(method))
                {
                    await HandleForwardAsync(client, stream, buffer, headerLength, totalLength, target, options, ct).ConfigureAwait(false);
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
        CancellationToken ct)
    {
        if (!TryParseHostPort(target, defaultPort: 0, out var host, out var port))
        {
            WriteLog(LogLevel.Debug, LogEvents.ProxyProtocolError, "代理协议错误：CONNECT 目标不合法。");
            await TryWriteErrorAsync(clientStream, 400, "Bad Request", ct).ConfigureAwait(false);
            return;
        }

        using var upstream = await ConnectUpstreamAsync(host, port, options, ct).ConfigureAwait(false);
        if (upstream is null)
        {
            await TryWriteErrorAsync(clientStream, 502, "Bad Gateway", ct).ConfigureAwait(false);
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

    private async Task HandleForwardAsync(
        TcpClient client,
        NetworkStream clientStream,
        byte[] buffer,
        int headerLength,
        int totalLength,
        string target,
        ProxyOptions options,
        CancellationToken ct)
    {
        if (!TryResolveForwardTarget(target, buffer.AsSpan(0, headerLength), out var host, out var port))
        {
            WriteLog(LogLevel.Debug, LogEvents.ProxyProtocolError, "代理协议错误：转发目标不合法或不是 http:// 绝对地址。");
            await TryWriteErrorAsync(clientStream, 400, "Bad Request", ct).ConfigureAwait(false);
            return;
        }

        using var upstream = await ConnectUpstreamAsync(host, port, options, ct).ConfigureAwait(false);
        if (upstream is null)
        {
            await TryWriteErrorAsync(clientStream, 502, "Bad Gateway", ct).ConfigureAwait(false);
            return;
        }

        var upstreamStream = upstream.GetStream();
        await upstreamStream.WriteAsync(buffer.AsMemory(0, totalLength), ct).ConfigureAwait(false);
        await upstreamStream.FlushAsync(ct).ConfigureAwait(false);
        await RelayBothAsync(client, upstream, options.IdleTimeout, ct).ConfigureAwait(false);
    }

    private async Task<TcpClient?> ConnectUpstreamAsync(string host, int port, ProxyOptions options, CancellationToken ct)
    {
        var client = new TcpClient();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(options.ConnectTimeout);
            await client.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
            client.NoDelay = true;
            return client;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            client.Dispose();
            WriteLog(LogLevel.Warn, LogEvents.ProxyUpstreamConnectFailed, $"上游连接超时：{host}:{port}");
            RaiseError($"上游连接超时：{host}:{port}");
            return null;
        }
        catch (SocketException ex)
        {
            client.Dispose();
            WriteLog(LogLevel.Warn, LogEvents.ProxyUpstreamConnectFailed, $"上游连接失败：{host}:{port}（{ex.SocketErrorCode}）");
            RaiseError($"上游连接失败：{host}:{port}");
            return null;
        }
        catch (ArgumentException)
        {
            client.Dispose();
            WriteLog(LogLevel.Warn, LogEvents.ProxyUpstreamConnectFailed, $"上游地址非法：{host}:{port}");
            RaiseError("上游地址非法。");
            return null;
        }
    }

    private static async Task<(byte[] Buffer, int HeaderLength, int TotalLength)?> ReadHeaderAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[MaxHeaderBytes];
        var total = 0;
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

    private static async Task CopyAsync(Stream source, Stream destination, TimeSpan idleTimeout, CancellationToken ct)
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

    private static async Task ObserveAsync(Task task)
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

    private static void ShutdownSend(TcpClient client)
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

    private void WriteLog(LogLevel level, string eventId, string message) =>
        _log.Write(new LogEntry(_clock.UtcNow, level, Category, eventId, message));
}
