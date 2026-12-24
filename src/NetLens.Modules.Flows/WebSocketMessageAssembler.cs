namespace NetLens.Modules.Flows;

using System.IO.Compression;
using System.Text;
using System.Text.Unicode;
using NetLens.Kernel.Models;

/// <summary>permessage-deflate 协商结果（RFC 7692），按方向区分是否上下文接管。</summary>
/// <param name="ClientContextTakeover">客户端→服务端方向保留压缩上下文。</param>
/// <param name="ServerContextTakeover">服务端→客户端方向保留压缩上下文。</param>
public sealed record WebSocketDeflateOptions(bool ClientContextTakeover, bool ServerContextTakeover)
{
    /// <summary>从 101 响应的 <c>Sec-WebSocket-Extensions</c> 解析协商结果；未协商压缩时返回 <c>null</c>。</summary>
    /// <param name="headers">101 响应头。</param>
    public static WebSocketDeflateOptions? FromResponse(HttpHeaders headers)
    {
        var value = headers.Get("Sec-WebSocket-Extensions");
        if (string.IsNullOrEmpty(value) || !value.Contains("permessage-deflate", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return new WebSocketDeflateOptions(
            !value.Contains("client_no_context_takeover", StringComparison.OrdinalIgnoreCase),
            !value.Contains("server_no_context_takeover", StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// WebSocket 帧级解析与消息聚合（RFC 6455 + RFC 7692）：按方向喂入连续字节，输出完整消息。
/// 数据帧的分片按 continuation 合并，控制帧（close/ping/pong）即时输出，可插入分片之间。
/// </summary>
/// <remarks>
/// 只做分帧与聚合，不解析业务载荷。ponytail: 解压只支持 permessage-deflate（<see cref="EnablePerMessageDeflate"/>），
/// 其余扩展按未知透传；解压失败保留原始压缩字节并置 <see cref="WebSocketMessage.DecompressError"/>，不中断会话。
/// 消息超过 <see cref="MaxMessageBytes"/> 或帧序非法时置 <see cref="Error"/> 并停止该方向的输出，不抛异常打断上层。
/// </remarks>
public sealed class WebSocketMessageAssembler
{
    /// <summary>单条消息载荷上限（含解压后输出，超出即判错误并丢弃）。</summary>
    public const int MaxMessageBytes = 16 * 1024 * 1024;

    private static readonly byte[] DeflateTail = [0x00, 0x00, 0xff, 0xff];

    private byte[] _buffer = [];
    private int _start;
    private int _count;

    private List<byte>? _fragments;
    private WebSocketOpCode _fragmentOpCode;
    private DateTimeOffset _fragmentStartedAt;
    private int _fragmentFrames;
    private int _fragmentBytes;
    private bool _fragmentCompressed;

    private bool _deflate;
    private bool _contextTakeover;
    private AppendableStream? _deflateInput;
    private DeflateStream? _inflater;

    /// <summary>最近一次错误（超限、帧序非法）；置位后该方向不再输出消息。</summary>
    public string? Error { get; private set; }

    /// <summary>启用 permessage-deflate 解压（按握手协商结果，每个方向单独设置）。</summary>
    /// <param name="contextTakeover">该方向是否保留压缩上下文（无 <c>no_context_takeover</c> 即为保留）。</param>
    public void EnablePerMessageDeflate(bool contextTakeover)
    {
        _deflate = true;
        _contextTakeover = contextTakeover;
    }

    /// <summary>喂入某方向的连续字节，返回本次新完成的完整消息。</summary>
    /// <param name="data">连续字节块。</param>
    /// <param name="timestamp">该块到达时间。</param>
    public IReadOnlyList<WebSocketMessage> Append(ReadOnlyMemory<byte> data, DateTimeOffset timestamp)
    {
        if (Error is not null)
        {
            return Array.Empty<WebSocketMessage>();
        }

        if (data.IsEmpty)
        {
            return Array.Empty<WebSocketMessage>();
        }

        AppendToBuffer(data);
        List<WebSocketMessage>? messages = null;
        while (TryReadFrame(out var opCode, out var final, out var compressed, out var payload))
        {
            if (opCode >= WebSocketOpCode.Close)
            {
                (messages ??= []).Add(CreateMessage(opCode, payload, 1, timestamp, timestamp, compressed: false));
                continue;
            }

            if (opCode == WebSocketOpCode.Continuation)
            {
                if (_fragments is null)
                {
                    Fail("收到无起始分片的续帧。");
                    return messages ?? [];
                }

                _fragments.AddRange(payload);
                _fragmentFrames++;
                _fragmentBytes += payload.Length;
                if (_fragmentBytes > MaxMessageBytes)
                {
                    Fail("WebSocket 分片消息超过上限。");
                    return messages ?? [];
                }

                if (final)
                {
                    (messages ??= []).Add(CompleteFragment(timestamp));
                }

                continue;
            }

            if (_fragments is not null)
            {
                Fail("分片消息未结束就收到新的数据帧。");
                return messages ?? [];
            }

            if (payload.Length > MaxMessageBytes)
            {
                Fail("WebSocket 消息超过上限。");
                return messages ?? [];
            }

            if (final)
            {
                (messages ??= []).Add(CreateMessage(opCode, payload, 1, timestamp, timestamp, compressed));
                continue;
            }

            _fragments = new List<byte>(payload);
            _fragmentOpCode = opCode;
            _fragmentStartedAt = timestamp;
            _fragmentFrames = 1;
            _fragmentBytes = payload.Length;
            _fragmentCompressed = compressed;
        }

        return messages ?? [];
    }

    private WebSocketMessage CompleteFragment(DateTimeOffset timestamp)
    {
        var message = CreateMessage(
            _fragmentOpCode,
            [.. _fragments!],
            _fragmentFrames,
            _fragmentStartedAt,
            timestamp,
            _fragmentCompressed);
        _fragments = null;
        _fragmentFrames = 0;
        _fragmentBytes = 0;
        _fragmentCompressed = false;
        return message;
    }

    private WebSocketMessage CreateMessage(
        WebSocketOpCode opCode,
        byte[] payload,
        int frames,
        DateTimeOffset startedAt,
        DateTimeOffset completedAt,
        bool compressed)
    {
        if (opCode == WebSocketOpCode.Close)
        {
            var (code, reason) = ParseClose(payload);
            return new WebSocketMessage(opCode, payload, frames, startedAt, completedAt, CloseStatusCode: code, CloseReason: reason);
        }

        var decompressed = compressed ? Inflate(payload) : null;
        var bytes = decompressed ?? payload;
        var invalidUtf8 = opCode == WebSocketOpCode.Text && !Utf8.IsValid(bytes);
        return new WebSocketMessage(
            opCode,
            bytes,
            frames,
            startedAt,
            completedAt,
            compressed,
            decompressed is null && compressed ? _decompressError : null,
            InvalidUtf8: invalidUtf8);
    }

    private string? _decompressError;

    /// <summary>按协商结果解压一条消息；失败返回 <c>null</c> 并记录原因（保留原始压缩字节）。</summary>
    private byte[]? Inflate(byte[] payload)
    {
        if (!_deflate || payload.Length == 0)
        {
            return null;
        }

        try
        {
            var output = new MemoryStream(payload.Length * 4);
            var buffer = new byte[8192];
            if (_contextTakeover)
            {
                _deflateInput ??= new AppendableStream();
                _inflater ??= new DeflateStream(_deflateInput, CompressionMode.Decompress, leaveOpen: true);
                _deflateInput.Append(payload);
                _deflateInput.Append(DeflateTail);
                int read;
                while ((read = _inflater.Read(buffer, 0, buffer.Length)) > 0)
                {
                    output.Write(buffer, 0, read);
                    if (output.Length > MaxMessageBytes)
                    {
                        throw new InvalidOperationException("解压输出超过上限。");
                    }
                }
            }
            else
            {
                using var input = new MemoryStream([.. payload, .. DeflateTail]);
                using var inflater = new DeflateStream(input, CompressionMode.Decompress);
                int read;
                while ((read = inflater.Read(buffer, 0, buffer.Length)) > 0)
                {
                    output.Write(buffer, 0, read);
                    if (output.Length > MaxMessageBytes)
                    {
                        throw new InvalidOperationException("解压输出超过上限。");
                    }
                }
            }

            _decompressError = null;
            return [.. output.ToArray()];
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException)
        {
            // 降级：保留原始压缩字节并标记原因，不中断会话。
            _decompressError = ex.Message;
            _deflateInput = null;
            _inflater = null;
            return null;
        }
    }

    private static (int? Code, string? Reason) ParseClose(byte[] payload)
    {
        if (payload.Length < 2)
        {
            return (null, null);
        }

        var code = (payload[0] << 8) | payload[1];
        var reason = payload.Length > 2 ? Encoding.UTF8.GetString(payload, 2, payload.Length - 2) : string.Empty;
        return (code, reason);
    }

    private void Fail(string reason)
    {
        Error ??= reason;
        _fragments = null;
        _start = 0;
        _count = 0;
    }

    private bool TryReadFrame(out WebSocketOpCode opCode, out bool final, out bool compressed, out byte[] payload)
    {
        opCode = WebSocketOpCode.Continuation;
        final = false;
        compressed = false;
        payload = [];
        if (_count < 2)
        {
            return false;
        }

        var span = _buffer.AsSpan(_start, _count);
        final = (span[0] & 0x80) != 0;
        compressed = (span[0] & 0x40) != 0;
        opCode = (WebSocketOpCode)(span[0] & 0x0f);
        var masked = (span[1] & 0x80) != 0;
        long length = span[1] & 0x7f;
        var pos = 2;
        if (length == 126)
        {
            if (_count < pos + 2)
            {
                return false;
            }

            length = (span[pos] << 8) | span[pos + 1];
            pos += 2;
        }
        else if (length == 127)
        {
            if (_count < pos + 8)
            {
                return false;
            }

            length = 0;
            for (var i = 0; i < 8; i++)
            {
                length = (length << 8) | span[pos + i];
            }

            pos += 8;
        }

        if (length < 0 || length > MaxMessageBytes)
        {
            Fail("WebSocket 帧长度非法或超过上限。");
            return false;
        }

        Span<byte> mask = stackalloc byte[4];
        if (masked)
        {
            if (_count < pos + 4)
            {
                return false;
            }

            span.Slice(pos, 4).CopyTo(mask);
            pos += 4;
        }

        if (_count < pos + (int)length)
        {
            return false;
        }

        payload = new byte[length];
        span.Slice(pos, (int)length).CopyTo(payload);
        if (masked)
        {
            for (var i = 0; i < payload.Length; i++)
            {
                payload[i] ^= mask[i & 3];
            }
        }

        _start += pos + (int)length;
        _count -= pos + (int)length;
        if (_count == 0)
        {
            _start = 0;
        }

        return true;
    }

    private void AppendToBuffer(ReadOnlyMemory<byte> data)
    {
        var needed = _count + data.Length;
        if (_start + needed > _buffer.Length)
        {
            if (_start > 0)
            {
                Buffer.BlockCopy(_buffer, _start, _buffer, 0, _count);
                _start = 0;
            }

            if (needed > _buffer.Length)
            {
                Array.Resize(ref _buffer, Math.Max(needed, Math.Max(256, _buffer.Length * 2)));
            }
        }

        data.Span.CopyTo(_buffer.AsSpan(_start + _count));
        _count = needed;
    }

    /// <summary>可增量追加的只读流：供有状态解压器按需读取，无数据时返回 0。</summary>
    private sealed class AppendableStream : Stream
    {
        private byte[] _data = new byte[8192];
        private int _offset;
        private int _count;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => _count;

        public override long Position
        {
            get => _count;
            set => throw new NotSupportedException();
        }

        public void Append(ReadOnlySpan<byte> data)
        {
            if (_offset + _count + data.Length > _data.Length)
            {
                if (_count + data.Length > _data.Length)
                {
                    var size = Math.Max(_count + data.Length, _data.Length * 2);
                    Array.Resize(ref _data, size);
                }

                Buffer.BlockCopy(_data, _offset, _data, 0, _count);
                _offset = 0;
            }

            data.CopyTo(_data.AsSpan(_offset + _count));
            _count += data.Length;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var read = Math.Min(buffer.Length, _count);
            if (read <= 0)
            {
                return 0;
            }

            _data.AsSpan(_offset, read).CopyTo(buffer);
            _offset += read;
            _count -= read;
            if (_count == 0)
            {
                _offset = 0;
            }

            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
