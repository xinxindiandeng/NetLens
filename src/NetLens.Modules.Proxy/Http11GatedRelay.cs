using System.Globalization;
using System.Text;
using NetLens.Kernel.Boundary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

namespace NetLens.Modules.Proxy;

/// <summary>分帧请求的规则闸结果：<see cref="Abort"/> 为中止（由调用方回 403），<see cref="Head"/> 非空表示改写后的请求头。</summary>
internal readonly record struct Http11GateOutcome(bool Abort, byte[]? Head)
{
    /// <summary>原样继续（不中断、不改写）。</summary>
    public static Http11GateOutcome Continue { get; } = new(false, null);

    /// <summary>中止（调用方回 403 并结束连接）。</summary>
    public static Http11GateOutcome AbortRequest { get; } = new(true, null);
}

/// <summary>
/// 解密后的 HTTP/1.1 按请求分帧中继：逐个请求「读头 → 过规则闸 → 写上游 → 按 Content-Length / chunked 搬正文」，
/// 因此 keep-alive 连接上的每个请求都能暂停；响应方向仍按字节透传（与 <see cref="ProxyPlaintextTap.RelayTlsAsync"/> 同口径）。
/// 头超上限、异常分块、协议升级等无法分帧的情形退回「已读字节原样写上游 + 请求方向裸中继」，保住连通性。
/// ponytail: 只分帧请求方向；TLS 内的 Upgrade / CONNECT 隧道不做请求级暂停（退回裸中继）。
/// </summary>
internal static class Http11GatedRelay
{
    private const int RelayBufferBytes = 16 * 1024;
    private const int MaxHeaderBytes = 16 * 1024;

    /// <summary>按请求分帧中继，直到连接结束、无法分帧退回裸中继或闸中止。</summary>
    /// <param name="client">客户端侧明文流（解密后的 TLS 流）。</param>
    /// <param name="upstream">上游侧明文流。</param>
    /// <param name="sink">明文观测接收器（可空，为空时不上报）。</param>
    /// <param name="connectionId">连接编号。</param>
    /// <param name="idleTimeout">空闲超时。</param>
    /// <param name="prelude">已从客户端读到的字节（首请求前缀，可空）。</param>
    /// <param name="gate">请求闸：返回中止或改写后的请求头。</param>
    /// <param name="rejectAsync">中止时向客户端回拒（在响应方向停下之后调用，避免并发写同一流）。</param>
    /// <param name="onSinkError">观测回调失败通知（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task RelayAsync(
        Stream client,
        Stream upstream,
        IProxyPlaintextSink? sink,
        long connectionId,
        TimeSpan idleTimeout,
        ReadOnlyMemory<byte> prelude,
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<Http11GateOutcome>> gate,
        Func<Stream, CancellationToken, Task> rejectAsync,
        Action<Exception>? onSinkError,
        CancellationToken ct)
    {
        using var relayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var response = ProxyPlaintextTap.CopyDirectionAsync(
            upstream, client, PacketDirection.Inbound, sink, connectionId, idleTimeout, onSinkError, relayCts.Token);

        var reader = new BufferedReader(client, prelude, idleTimeout);
        try
        {
            while (!relayCts.IsCancellationRequested)
            {
                int headEnd;
                var framed = true;
                while ((headEnd = reader.IndexOfHeaderEnd()) < 0)
                {
                    if (reader.Available > MaxHeaderBytes || !await reader.FillAsync(ct).ConfigureAwait(false))
                    {
                        framed = false;
                        break;
                    }
                }

                if (!framed)
                {
                    await FallbackAsync(reader, upstream, sink, connectionId, onSinkError, ct).ConfigureAwait(false);
                    return;
                }

                var head = reader.Peek()[..(headEnd + 4)];
                if (!TryReadFraming(head, out var framing))
                {
                    await FallbackAsync(reader, upstream, sink, connectionId, onSinkError, ct).ConfigureAwait(false);
                    return;
                }

                var outcome = await gate(head, ct).ConfigureAwait(false);
                if (outcome.Abort)
                {
                    // 先停响应方向再回 403：同一条明文流不能有两个写者。
                    relayCts.Cancel();
                    await HttpProxyServer.ObserveAsync(response).ConfigureAwait(false);
                    await rejectAsync(client, CancellationToken.None).ConfigureAwait(false);
                    return;
                }

                reader.Consume(headEnd + 4);
                var outHead = outcome.Head is { } edited ? edited.AsMemory() : head;
                if (!await ForwardAsync(upstream, outHead, sink, connectionId, onSinkError, ct).ConfigureAwait(false))
                {
                    return;
                }

                if (!await PumpBodyAsync(reader, upstream, sink, connectionId, onSinkError, framing, ct).ConfigureAwait(false))
                {
                    return;
                }
            }
        }
        finally
        {
            relayCts.Cancel();
            await HttpProxyServer.ObserveAsync(response).ConfigureAwait(false);
        }
    }

    /// <summary>无法分帧：已读字节原样写上游，随后请求方向裸中继到连接结束（响应方向仍在跑）。</summary>
    private static async Task FallbackAsync(
        BufferedReader reader,
        Stream upstream,
        IProxyPlaintextSink? sink,
        long connectionId,
        Action<Exception>? onSinkError,
        CancellationToken ct)
    {
        var available = reader.Available;
        if (available > 0)
        {
            var chunk = reader.Peek()[..available];
            reader.Consume(available);
            if (!await ForwardAsync(upstream, chunk, sink, connectionId, onSinkError, ct).ConfigureAwait(false))
            {
                return;
            }
        }

        await ProxyPlaintextTap.CopyDirectionAsync(
            reader.Source, upstream, PacketDirection.Outbound, sink, connectionId, reader.IdleTimeout, onSinkError, ct).ConfigureAwait(false);
    }

    /// <summary>搬正文：按分帧结果精确搬运，保证下一个请求头从这里之后开始。</summary>
    private static async Task<bool> PumpBodyAsync(
        BufferedReader reader,
        Stream upstream,
        IProxyPlaintextSink? sink,
        long connectionId,
        Action<Exception>? onSinkError,
        Http11Framing framing,
        CancellationToken ct)
    {
        if (framing.Kind == BodyKind.None)
        {
            return true;
        }

        if (framing.Kind == BodyKind.Length)
        {
            return await PumpExactlyAsync(reader, upstream, sink, connectionId, onSinkError, framing.Length, ct).ConfigureAwait(false);
        }

        while (true)
        {
            var lineEnd = await ReadLineAsync(reader, ct).ConfigureAwait(false);
            if (lineEnd < 0)
            {
                return false;
            }

            var sizeText = Encoding.ASCII.GetString(reader.Peek()[..lineEnd].Span);
            var semicolon = sizeText.IndexOf(';', StringComparison.Ordinal);
            if (semicolon >= 0)
            {
                sizeText = sizeText[..semicolon];
            }

            if (!int.TryParse(sizeText.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var size) || size < 0)
            {
                return false;
            }

            // 块大小行（含扩展）本身也是要转发的字节，先写再前进。
            if (!await ForwardAsync(upstream, reader.Peek()[..(lineEnd + 2)], sink, connectionId, onSinkError, ct).ConfigureAwait(false))
            {
                return false;
            }

            reader.Consume(lineEnd + 2);
            if (size == 0)
            {
                // 末块（"0" + CRLF）之后是 trailer，以空行结束；这里没有块数据要搬。
                break;
            }

            // 块数据 + 块尾 CRLF 一起搬，搬完整块与尾随空格都不会错位。
            if (!await PumpExactlyAsync(reader, upstream, sink, connectionId, onSinkError, size + 2L, ct).ConfigureAwait(false))
            {
                return false;
            }
        }

        // 末块之后是 trailer：直接空行结束，或若干 trailer 行后空行结束。
        while (true)
        {
            if (reader.Available < 2 && !await reader.FillAsync(ct).ConfigureAwait(false))
            {
                return false;
            }

            var peek = reader.Peek().Span;
            if (peek.Length >= 2 && peek[0] == '\r' && peek[1] == '\n')
            {
                if (!await ForwardAsync(upstream, reader.Peek()[..2], sink, connectionId, onSinkError, ct).ConfigureAwait(false))
                {
                    return false;
                }

                reader.Consume(2);
                return true;
            }

            var trailerEnd = reader.IndexOfHeaderEnd();
            if (trailerEnd >= 0)
            {
                return await PumpExactlyAsync(reader, upstream, sink, connectionId, onSinkError, trailerEnd + 4L, ct).ConfigureAwait(false);
            }

            if (reader.Available > MaxHeaderBytes)
            {
                return false;
            }
        }
    }

    private static async ValueTask<int> ReadLineAsync(BufferedReader reader, CancellationToken ct)
    {
        while (true)
        {
            var index = reader.IndexOfCrlf();
            if (index >= 0)
            {
                return index;
            }

            if (reader.Available > MaxHeaderBytes || !await reader.FillAsync(ct).ConfigureAwait(false))
            {
                return -1;
            }
        }
    }

    private static async Task<bool> PumpExactlyAsync(
        BufferedReader reader,
        Stream upstream,
        IProxyPlaintextSink? sink,
        long connectionId,
        Action<Exception>? onSinkError,
        long count,
        CancellationToken ct)
    {
        var remaining = count;
        while (remaining > 0)
        {
            if (reader.Available == 0 && !await reader.FillAsync(ct).ConfigureAwait(false))
            {
                return false;
            }

            var take = (int)Math.Min(remaining, reader.Available);
            var chunk = reader.Peek()[..take];
            reader.Consume(take);
            if (!await ForwardAsync(upstream, chunk, sink, connectionId, onSinkError, ct).ConfigureAwait(false))
            {
                return false;
            }

            remaining -= take;
        }

        return true;
    }

    /// <summary>上报明文（有接收器时）并写上游，与裸中继的观测口径一致。</summary>
    private static async Task<bool> ForwardAsync(
        Stream upstream,
        ReadOnlyMemory<byte> chunk,
        IProxyPlaintextSink? sink,
        long connectionId,
        Action<Exception>? onSinkError,
        CancellationToken ct)
    {
        try
        {
            if (sink is not null)
            {
                await ProxyPlaintextTap.ReportAsync(
                    sink, connectionId, PacketDirection.Outbound, chunk, onSinkError, ct).ConfigureAwait(false);
            }

            await upstream.WriteAsync(chunk, ct).ConfigureAwait(false);
            await upstream.FlushAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            return false;
        }
    }

    /// <summary>请求体分帧：无正文 / Content-Length / chunked（其余编码与协议升级视为不可分帧）。</summary>
    private static bool TryReadFraming(ReadOnlyMemory<byte> head, out Http11Framing framing)
    {
        framing = Http11Framing.None;
        long? length = null;
        var chunked = false;
        var text = Encoding.ASCII.GetString(head.Span);
        foreach (var line in text.Split("\r\n").Skip(1))
        {
            if (line.Length == 0)
            {
                break;
            }

            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
            {
                if (!value.Contains("chunked", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                chunked = true;
            }
            else if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed < 0)
                {
                    return false;
                }

                length = parsed;
            }
            else if (name.Equals("Upgrade", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        framing = chunked
            ? new Http11Framing(BodyKind.Chunked, 0)
            : length is { } known ? new Http11Framing(BodyKind.Length, known) : Http11Framing.None;
        return true;
    }

    private enum BodyKind
    {
        None,
        Length,
        Chunked,
    }

    private readonly record struct Http11Framing(BodyKind Kind, long Length)
    {
        public static Http11Framing None => new(BodyKind.None, 0);
    }

    /// <summary>客户端明细文流的带缓冲读取器：只在需要时向底层流要字节，空闲超时按连接结束处理。</summary>
    private sealed class BufferedReader
    {
        private readonly byte[] _buffer;
        private int _start;
        private int _end;

        public BufferedReader(Stream source, ReadOnlyMemory<byte> prelude, TimeSpan idleTimeout)
        {
            Source = source;
            IdleTimeout = idleTimeout;
            _buffer = new byte[Math.Max(RelayBufferBytes, prelude.Length)];
            prelude.CopyTo(_buffer);
            _end = prelude.Length;
        }

        public Stream Source { get; }

        public TimeSpan IdleTimeout { get; }

        public int Available => _end - _start;

        public ReadOnlyMemory<byte> Peek() => _buffer.AsMemory(_start, Available);

        public void Consume(int count) => _start += count;

        public int IndexOfHeaderEnd()
        {
            var index = _buffer.AsSpan(_start, Available).IndexOf("\r\n\r\n"u8);
            return index < 0 ? -1 : index;
        }

        public int IndexOfCrlf()
        {
            var index = _buffer.AsSpan(_start, Available).IndexOf("\r\n"u8);
            return index < 0 ? -1 : index;
        }

        public async ValueTask<bool> FillAsync(CancellationToken ct)
        {
            if (_start > 0)
            {
                _buffer.AsSpan(_start, Available).CopyTo(_buffer);
                _end = Available;
                _start = 0;
            }

            if (_end == _buffer.Length)
            {
                // 缓冲已满还没找到边界：交给调用方按「不可分帧」处理。
                return true;
            }

            int read;
            using (var idle = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                idle.CancelAfter(IdleTimeout);
                try
                {
                    read = await Source.ReadAsync(_buffer.AsMemory(_end), idle.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    return false;
                }
            }

            _end += read;
            return read > 0;
        }
    }
}
