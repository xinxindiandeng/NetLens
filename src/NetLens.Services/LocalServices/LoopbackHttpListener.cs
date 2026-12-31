namespace NetLens.Services.LocalServices;

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>
/// 极简本地 HTTP/1.1 监听器（仅本地服务面板使用）：单请求单响应、<c>Connection: close</c>、默认只监听回环地址。
/// 不做 chunked / keep-alive / TLS；请求头上限 16 KB、正文上限 256 KB，超出返回 413；
/// 并发连接上限 64（超出返回 503）、单连接读写超时 10 秒。
/// </summary>
internal sealed class LoopbackHttpListener : IDisposable
{
    private const int MaxHeaderBytes = 16 * 1024;
    private const int MaxBodyBytes = 256 * 1024;

    /// <summary>审计 AUD-03：并发连接上限，超出直接返回 503，防止本机其他进程用大量空连接耗尽线程与内存。</summary>
    private const int MaxConcurrentConnections = 64;

    /// <summary>审计 AUD-02：单连接读写超时（防慢速发送请求头长期占用连接）。</summary>
    private static readonly TimeSpan ConnectionTimeout = TimeSpan.FromSeconds(10);

    private readonly Func<LoopbackHttpRequest, LoopbackHttpResponse> _handler;
    private readonly Action<LoopbackHttpRequest, LoopbackHttpResponse, double>? _onCompleted;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;
    private int _port;
    private int _activeConnections;

    /// <summary>构造监听器。</summary>
    /// <param name="handler">请求处理器（同步，返回响应）。</param>
    /// <param name="onCompleted">请求完成回调（请求、响应、耗时毫秒）。</param>
    public LoopbackHttpListener(
        Func<LoopbackHttpRequest, LoopbackHttpResponse> handler,
        Action<LoopbackHttpRequest, LoopbackHttpResponse, double>? onCompleted = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _handler = handler;
        _onCompleted = onCompleted;
    }

    /// <summary>是否正在监听。</summary>
    public bool IsRunning => _listener is not null;

    /// <summary>实际监听端口（<c>Start</c> 后有效；端口传 0 时为系统分配端口）。</summary>
    public int Port => _port;

    /// <summary>开始监听并返回实际端口。</summary>
    /// <param name="port">监听端口（0 表示系统自动分配，供测试 / 自检使用）。</param>
    /// <param name="address">监听地址（缺省回环 <c>127.0.0.1</c>）。</param>
    public int Start(int port, IPAddress? address = null)
    {
        if (IsRunning)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "local.http_already_running", "本地服务已在运行。"));
        }

        var listener = new TcpListener(address ?? IPAddress.Loopback, port);
        try
        {
            listener.Start();
        }
        catch (SocketException ex)
        {
            listener.Stop();
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "local.http_port_in_use",
                $"端口 {port} 无法绑定：{ex.Message}",
                Hint: "换一个端口，或停止占用该端口的程序。"));
        }

        _listener = listener;
        _port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, ct), CancellationToken.None);
        return _port;
    }

    /// <summary>停止监听并释放套接字（幂等）。</summary>
    public void Stop()
    {
        var listener = _listener;
        if (listener is null)
        {
            return;
        }

        _listener = null;
        try
        {
            _cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 已释放，忽略。
        }

        _cts?.Dispose();
        _cts = null;
        try
        {
            listener.Stop();
        }
        catch (SocketException)
        {
            // 套接字已关闭，忽略。
        }

        var loop = _acceptLoop;
        _acceptLoop = null;
        if (loop is not null && !loop.IsCompleted)
        {
            try
            {
                loop.Wait(TimeSpan.FromSeconds(1));
            }
            catch (AggregateException)
            {
                // 接受循环在停止时的取消 / 套接字异常均视为正常收尾。
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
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
            catch (SocketException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            // 审计 AUD-03：并发连接达到上限时直接回 503 并关闭，不在后台无限堆积连接任务。
            if (Interlocked.Increment(ref _activeConnections) > MaxConcurrentConnections)
            {
                Interlocked.Decrement(ref _activeConnections);
                _ = Task.Run(() => RejectBusyAsync(client, ct), CancellationToken.None);
                continue;
            }

            _ = Task.Run(
                async () =>
                {
                    try
                    {
                        await HandleClientAsync(client, ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref _activeConnections);
                    }
                },
                CancellationToken.None);
        }
    }

    private static CancellationTokenSource CreateConnectionTimeout(CancellationToken serverToken)
    {
        CancellationTokenSource timeout;
        try
        {
            timeout = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
        }
        catch (ObjectDisposedException)
        {
            // 服务在连接建立后立即停止并释放了监听 CTS：退化为已取消的独立超时源。
            timeout = new CancellationTokenSource();
            timeout.Cancel();
        }

        timeout.CancelAfter(ConnectionTimeout);
        return timeout;
    }

    private static async Task RejectBusyAsync(TcpClient client, CancellationToken ct)
    {
        using var connection = client;
        try
        {
            await WriteResponseAsync(
                connection,
                LoopbackHttpResponse.Json("{\"error\":\"server_busy\",\"message\":\"本地服务并发连接已达上限。\"}", 503),
                ct).ConfigureAwait(false);

            // 先把客户端已发出的请求读掉再关闭：否则带未读数据的 close 会触发 RST，客户端连 503 都读不到。
            var stream = connection.GetStream();
            using var drain = CancellationTokenSource.CreateLinkedTokenSource(ct);
            drain.CancelAfter(TimeSpan.FromMilliseconds(200));
            var buffer = new byte[4096];
            while (await stream.ReadAsync(buffer, drain.Token).ConfigureAwait(false) > 0)
            {
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
        {
            // 客户端提前断开或服务停止：忽略。
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using var connection = client;
        using var connectionTimeout = CreateConnectionTimeout(ct);
        var timeoutToken = connectionTimeout.Token;
        var started = Stopwatch.GetTimestamp();
        LoopbackHttpRequest? request = null;
        LoopbackHttpResponse response;
        try
        {
            request = await ReadRequestAsync(connection, timeoutToken).ConfigureAwait(false);
            if (request is null)
            {
                return;
            }

            response = _handler(request);
        }
        catch (LoopbackHttpException ex)
        {
            response = LoopbackHttpResponse.Text(ex.Message, ex.StatusCode);
        }
        catch (OperationCanceledException)
        {
            // 审计 AUD-02：连接超时（慢速请求头）或服务停止：直接关闭连接，不再回写。
            return;
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or InvalidOperationException or DecoderFallbackException)
        {
            response = LoopbackHttpResponse.Json("{\"error\":\"bad_request\",\"message\":\"请求无法解析。\"}", 400);
        }
        catch (Exception)
        {
            // 审计 AUD-04：处理器未预期异常统一转为 500，避免逃逸为未观察的任务异常。
            response = LoopbackHttpResponse.Json("{\"error\":\"internal_error\",\"message\":\"内部错误。\"}", 500);
        }

        try
        {
            await WriteResponseAsync(connection, response, timeoutToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
        {
            // 客户端提前断开或写入超时：不记录、不重试。
        }

        if (request is not null)
        {
            _onCompleted?.Invoke(request, response, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    private static async Task<LoopbackHttpRequest?> ReadRequestAsync(TcpClient client, CancellationToken ct)
    {
        var stream = client.GetStream();
        var header = new MemoryStream();
        var buffer = new byte[2048];
        var headerEnd = -1;
        while (headerEnd < 0)
        {
            var read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read <= 0)
            {
                return null;
            }

            header.Write(buffer, 0, read);
            if (header.Length > MaxHeaderBytes)
            {
                throw new LoopbackHttpException(413, "请求头超过 16 KB 上限。");
            }

            headerEnd = FindHeaderEnd(header.GetBuffer(), (int)header.Length);
        }

        var headerText = Encoding.ASCII.GetString(header.GetBuffer(), 0, headerEnd);
        var lines = headerText.Split("\r\n", StringSplitOptions.None);
        var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length < 2)
        {
            throw new LoopbackHttpException(400, "请求行非法。");
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
        }

        var bodyLength = 0;
        if (headers.TryGetValue("Content-Length", out var lengthText) && !int.TryParse(lengthText, out bodyLength))
        {
            throw new LoopbackHttpException(400, "Content-Length 非法。");
        }

        if (bodyLength < 0 || bodyLength > MaxBodyBytes)
        {
            throw new LoopbackHttpException(413, "请求正文超过 256 KB 上限。");
        }

        var body = new byte[bodyLength];
        var alreadyRead = (int)header.Length - (headerEnd + 4);
        var copied = Math.Min(alreadyRead, bodyLength);
        if (copied > 0)
        {
            Array.Copy(header.GetBuffer(), headerEnd + 4, body, 0, copied);
        }

        if (copied < bodyLength)
        {
            await stream.ReadExactlyAsync(body.AsMemory(copied, bodyLength - copied), ct).ConfigureAwait(false);
        }

        var target = requestLine[1];
        var queryIndex = target.IndexOf('?', StringComparison.Ordinal);
        var path = queryIndex >= 0 ? target[..queryIndex] : target;
        var query = queryIndex >= 0 ? target[(queryIndex + 1)..] : string.Empty;
        return new LoopbackHttpRequest(requestLine[0].ToUpperInvariant(), path, query, headers, Encoding.UTF8.GetString(body));
    }

    private static int FindHeaderEnd(byte[] data, int length)
    {
        for (var i = 0; i + 3 < length; i++)
        {
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
            {
                return i;
            }
        }

        return -1;
    }

    private static async Task WriteResponseAsync(TcpClient client, LoopbackHttpResponse response, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(response.Body);
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {response.StatusCode} {ReasonPhrase(response.StatusCode)}\r\n"
            + $"Content-Type: {response.ContentType}\r\n"
            + $"Content-Length: {body.Length}\r\n"
            + "Connection: close\r\n"
            + "Cache-Control: no-store\r\n"
            + "\r\n");
        var stream = client.GetStream();
        await stream.WriteAsync(head, ct).ConfigureAwait(false);
        if (body.Length > 0)
        {
            await stream.WriteAsync(body, ct).ConfigureAwait(false);
        }

        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static string ReasonPhrase(int statusCode) => statusCode switch
    {
        200 => "OK",
        202 => "Accepted",
        400 => "Bad Request",
        401 => "Unauthorized",
        404 => "Not Found",
        405 => "Method Not Allowed",
        408 => "Request Timeout",
        413 => "Payload Too Large",
        503 => "Service Unavailable",
        _ => "Internal Server Error",
    };
}

/// <summary>本地 HTTP 请求（路径不含查询串，查询串单独提供）。</summary>
internal sealed record LoopbackHttpRequest(
    string Method,
    string Path,
    string Query,
    IReadOnlyDictionary<string, string> Headers,
    string Body);

/// <summary>本地 HTTP 响应。</summary>
internal sealed record LoopbackHttpResponse(int StatusCode, string ContentType, string Body)
{
    /// <summary>JSON 响应。</summary>
    /// <param name="body">JSON 文本。</param>
    /// <param name="statusCode">HTTP 状态码。</param>
    public static LoopbackHttpResponse Json(string body, int statusCode = 200) =>
        new(statusCode, "application/json; charset=utf-8", body);

    /// <summary>纯文本响应。</summary>
    /// <param name="body">文本。</param>
    /// <param name="statusCode">HTTP 状态码。</param>
    public static LoopbackHttpResponse Text(string body, int statusCode = 200) =>
        new(statusCode, "text/plain; charset=utf-8", body);
}

/// <summary>本地 HTTP 解析 / 限制异常（映射到 4xx 响应）。</summary>
internal sealed class LoopbackHttpException : Exception
{
    /// <summary>构造异常。</summary>
    /// <param name="statusCode">HTTP 状态码。</param>
    /// <param name="message">中文原因。</param>
    public LoopbackHttpException(int statusCode, string message)
        : base(message) => StatusCode = statusCode;

    /// <summary>HTTP 状态码。</summary>
    public int StatusCode { get; }
}
