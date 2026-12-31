namespace NetLens.Modules.Proxy;

using System.Net.Sockets;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 代理明文观测的转发辅助：在双向中继的读路径上把明文块上报 <see cref="IProxyPlaintextSink"/> 后再写往对端。
/// 观测回调异常被隔离（交 <c>onSinkError</c> 记录），转发行为与未挂观测时一致。
/// </summary>
internal static class ProxyPlaintextTap
{
    private const int RelayBufferBytes = 16 * 1024;

    /// <summary>单向明文中继（与双向中继同口径：空闲超时即结束本方向；<paramref name="sink"/> 为空时只转发不上报）。</summary>
    /// <param name="source">读取方向来源流。</param>
    /// <param name="destination">写入方向目标流。</param>
    /// <param name="direction">观测方向。</param>
    /// <param name="sink">明文观测接收器（可空）。</param>
    /// <param name="connectionId">连接编号。</param>
    /// <param name="idleTimeout">空闲超时。</param>
    /// <param name="onSinkError">观测回调失败通知（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public static Task CopyDirectionAsync(
        Stream source,
        Stream destination,
        PacketDirection direction,
        IProxyPlaintextSink? sink,
        long connectionId,
        TimeSpan idleTimeout,
        Action<Exception>? onSinkError,
        CancellationToken ct) =>
        CopyAsync(source, destination, direction, sink, connectionId, idleTimeout, onSinkError, ct);

    /// <summary>TLS 明文双向中继（不做半关闭）：任一方向结束即取消另一方向。</summary>
    /// <param name="client">客户端侧明文流（解密后的 TLS 流）。</param>
    /// <param name="upstream">上游侧明文流（上游 TLS 流）。</param>
    /// <param name="sink">明文观测接收器。</param>
    /// <param name="connectionId">连接编号。</param>
    /// <param name="idleTimeout">空闲超时。</param>
    /// <param name="onSinkError">观测回调失败通知（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task RelayTlsAsync(
        Stream client,
        Stream upstream,
        IProxyPlaintextSink sink,
        long connectionId,
        TimeSpan idleTimeout,
        Action<Exception>? onSinkError,
        CancellationToken ct)
    {
        using var relayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var requestDirection = CopyAsync(client, upstream, PacketDirection.Outbound, sink, connectionId, idleTimeout, onSinkError, relayCts.Token);
        var responseDirection = CopyAsync(upstream, client, PacketDirection.Inbound, sink, connectionId, idleTimeout, onSinkError, relayCts.Token);
        await Task.WhenAny(requestDirection, responseDirection).ConfigureAwait(false);
        relayCts.Cancel();
        await HttpProxyServer.ObserveAsync(requestDirection).ConfigureAwait(false);
        await HttpProxyServer.ObserveAsync(responseDirection).ConfigureAwait(false);
    }

    /// <summary>TCP 明文双向中继（保留半关闭语义：客户端半关闭后仍等待上游响应）。</summary>
    /// <param name="client">客户端连接。</param>
    /// <param name="upstream">上游连接。</param>
    /// <param name="sink">明文观测接收器。</param>
    /// <param name="connectionId">连接编号。</param>
    /// <param name="idleTimeout">空闲超时。</param>
    /// <param name="onSinkError">观测回调失败通知（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task RelayTcpAsync(
        TcpClient client,
        TcpClient upstream,
        IProxyPlaintextSink sink,
        long connectionId,
        TimeSpan idleTimeout,
        Action<Exception>? onSinkError,
        CancellationToken ct)
    {
        var clientStream = client.GetStream();
        var upstreamStream = upstream.GetStream();
        using var relayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var requestDirection = CopyAsync(clientStream, upstreamStream, PacketDirection.Outbound, sink, connectionId, idleTimeout, onSinkError, relayCts.Token);
        var responseDirection = CopyAsync(upstreamStream, clientStream, PacketDirection.Inbound, sink, connectionId, idleTimeout, onSinkError, relayCts.Token);

        var first = await Task.WhenAny(requestDirection, responseDirection).ConfigureAwait(false);
        if (ReferenceEquals(first, requestDirection))
        {
            // 客户端结束发送（半关闭）：通知上游并继续等待响应方向。
            HttpProxyServer.ShutdownSend(upstream);
            await HttpProxyServer.ObserveAsync(responseDirection).ConfigureAwait(false);
            HttpProxyServer.ShutdownSend(client);
        }
        else
        {
            // 上游结束响应：通知客户端并收尾请求方向。
            HttpProxyServer.ShutdownSend(client);
        }

        relayCts.Cancel();
        await HttpProxyServer.ObserveAsync(requestDirection).ConfigureAwait(false);
        await HttpProxyServer.ObserveAsync(responseDirection).ConfigureAwait(false);
    }

    /// <summary>上报已读到的明文块（异常隔离：观测失败不阻断转发）。</summary>
    /// <param name="sink">明文观测接收器。</param>
    /// <param name="connectionId">连接编号。</param>
    /// <param name="direction">数据方向。</param>
    /// <param name="data">明文字节块。</param>
    /// <param name="onSinkError">观测回调失败通知（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public static async ValueTask ReportAsync(
        IProxyPlaintextSink sink,
        long connectionId,
        PacketDirection direction,
        ReadOnlyMemory<byte> data,
        Action<Exception>? onSinkError,
        CancellationToken ct)
    {
        try
        {
            await sink.OnPlaintextAsync(connectionId, direction, data, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 停止流程触发的取消属预期。
        }
        catch (Exception ex)
        {
            onSinkError?.Invoke(ex);
        }
    }

    /// <summary>
    /// HTTP/2 明文双向中继（MITM 内 ALPN 协商为 h2）：读路径上同时上报明文落库、喂入 <see cref="Http2ClientCodec"/>
    /// 解析帧、把完成的事务交 <see cref="IProxyExchangeSink"/>（异常隔离）；任一方向结束即取消另一方向，最后刷出未完成流。
    /// </summary>
    /// <param name="client">客户端侧明文流。</param>
    /// <param name="upstream">上游侧明文流。</param>
    /// <param name="sink">明文观测接收器（可空：只解析不落原始明文）。</param>
    /// <param name="connectionId">连接编号。</param>
    /// <param name="codec">HTTP/2 帧解析器。</param>
    /// <param name="exchanges">事务观测接收器。</param>
    /// <param name="idleTimeout">空闲超时。</param>
    /// <param name="onSinkError">观测/解析回调失败通知（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task RelayHttp2Async(
        Stream client,
        Stream upstream,
        IProxyPlaintextSink? sink,
        long connectionId,
        Http2ClientCodec codec,
        IProxyExchangeSink exchanges,
        TimeSpan idleTimeout,
        Action<Exception>? onSinkError,
        CancellationToken ct)
    {
        var tap = new Http2Tap(sink, connectionId, codec, exchanges, onSinkError);
        using var relayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var requestDirection = tap.CopyAsync(client, upstream, PacketDirection.Outbound, idleTimeout, relayCts.Token);
        var responseDirection = tap.CopyAsync(upstream, client, PacketDirection.Inbound, idleTimeout, relayCts.Token);
        await Task.WhenAny(requestDirection, responseDirection).ConfigureAwait(false);
        relayCts.Cancel();
        await HttpProxyServer.ObserveAsync(requestDirection).ConfigureAwait(false);
        await HttpProxyServer.ObserveAsync(responseDirection).ConfigureAwait(false);
        await tap.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task CopyAsync(
        Stream source,
        Stream destination,
        PacketDirection direction,
        IProxyPlaintextSink? sink,
        long connectionId,
        TimeSpan idleTimeout,
        Action<Exception>? onSinkError,
        CancellationToken ct)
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

            if (sink is not null)
            {
                await ReportAsync(sink, connectionId, direction, buffer.AsMemory(0, read), onSinkError, ct).ConfigureAwait(false);
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            await destination.FlushAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>HTTP/2 中继的单连接上下文：读块 → 明文上报 → 帧解析 → 事务上报 → 写对端。</summary>
    private sealed class Http2Tap
    {
        private readonly IProxyPlaintextSink? _sink;
        private readonly long _connectionId;
        private readonly Http2ClientCodec _codec;
        private readonly IProxyExchangeSink _exchanges;
        private readonly Action<Exception>? _onError;

        public Http2Tap(
            IProxyPlaintextSink? sink,
            long connectionId,
            Http2ClientCodec codec,
            IProxyExchangeSink exchanges,
            Action<Exception>? onError)
        {
            _sink = sink;
            _connectionId = connectionId;
            _codec = codec;
            _exchanges = exchanges;
            _onError = onError;
        }

        public async Task CopyAsync(Stream source, Stream destination, PacketDirection direction, TimeSpan idleTimeout, CancellationToken ct)
        {
            var buffer = new byte[RelayBufferBytes];
            var http2Direction = direction == PacketDirection.Outbound ? Http2Direction.Request : Http2Direction.Response;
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

                var chunk = buffer.AsMemory(0, read);
                if (_sink is not null)
                {
                    await ReportAsync(_sink, _connectionId, direction, chunk, _onError, ct).ConfigureAwait(false);
                }

                var completed = _codec.Append(http2Direction, chunk, DateTimeOffset.UtcNow);
                if (completed.Count > 0)
                {
                    await SubmitAsync(completed, ct).ConfigureAwait(false);
                }

                await destination.WriteAsync(chunk, ct).ConfigureAwait(false);
                await destination.FlushAsync(ct).ConfigureAwait(false);
            }
        }

        public ValueTask FlushAsync(CancellationToken ct)
        {
            var remaining = _codec.Flush();
            return remaining.Count == 0 ? ValueTask.CompletedTask : SubmitAsync(remaining, ct);
        }

        private async ValueTask SubmitAsync(IReadOnlyList<Exchange> exchanges, CancellationToken ct)
        {
            try
            {
                await _exchanges.OnExchangesAsync(_connectionId, exchanges, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 停止流程触发的取消属预期。
            }
            catch (Exception ex)
            {
                _onError?.Invoke(ex);
            }
        }
    }
}
