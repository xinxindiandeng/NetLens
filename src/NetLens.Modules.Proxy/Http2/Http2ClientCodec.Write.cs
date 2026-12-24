namespace NetLens.Modules.Proxy;

using System.Globalization;
using NetLens.Kernel.Http2;
using NetLens.Kernel.Models;

/// <summary>
/// HTTP/2 写侧（主文档 §4.4 <c>Http2ClientCodec</c> 的主动改包/重分帧形态）：HPACK 重编码 + 按客户端声明的
/// SETTINGS_MAX_FRAME_SIZE 重分帧写出响应或 RST_STREAM。
/// </summary>
/// <remarks>
/// 写侧无状态：不推进本实例的观测流表/HPACK 解码状态；调用方把写出的字节直接发往客户端后，
/// 若还需让本实例记录改写后的响应，可再把同一字节块喂给 <see cref="Append"/>。
/// 头部块超长时按帧上限拆为 HEADERS + CONTINUATION（END_HEADERS 落在最后一帧）；响应体为空时 END_STREAM 落在 HEADERS 上。
/// </remarks>
public sealed partial class Http2ClientCodec
{
    /// <summary>HTTP/2 禁止出现的连接相关响应头（RFC 7540 §8.1.2.2）。</summary>
    private static readonly HashSet<string> ForbiddenResponseHeaders = new(StringComparer.Ordinal)
    {
        "connection",
        "keep-alive",
        "proxy-connection",
        "transfer-encoding",
        "upgrade",
    };

    /// <summary>写出完整响应（HEADERS/CONTINUATION + DATA），按对端 SETTINGS_MAX_FRAME_SIZE 分帧。</summary>
    /// <param name="target">写出目标流（通常为面向客户端的 TLS 流）。</param>
    /// <param name="streamId">客户端发起的流 ID（须 &gt; 0）。</param>
    /// <param name="response">响应模型（状态码 100..999；连接相关头与伪头会被过滤，头名转小写）。</param>
    /// <param name="ct">取消令牌。</param>
    public async ValueTask WriteResponseAsync(Stream target, int streamId, HttpResponseData response, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(response);
        ArgumentOutOfRangeException.ThrowIfLessThan(streamId, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(response.StatusCode, 100);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(response.StatusCode, 999);
        var frames = BuildResponseFrames(streamId, response);
        await target.WriteAsync(frames, ct).ConfigureAwait(false);
        await target.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>写出 RST_STREAM 帧（4 字节错误码，无标志位）。</summary>
    /// <param name="target">写出目标流。</param>
    /// <param name="streamId">要重置的流 ID（须 &gt; 0）。</param>
    /// <param name="errorCode">HTTP/2 错误码（如 8 = CANCEL）。</param>
    /// <param name="ct">取消令牌。</param>
    public static async ValueTask WriteRstStreamAsync(Stream target, int streamId, uint errorCode, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfLessThan(streamId, 1);
        var frame = BuildRstStreamFrame(streamId, errorCode);
        await target.WriteAsync(frame, ct).ConfigureAwait(false);
        await target.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>构造响应帧序列（HEADERS/CONTINUATION + DATA），供写出或单测断言帧结构。</summary>
    internal byte[] BuildResponseFrames(int streamId, HttpResponseData response)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentOutOfRangeException.ThrowIfLessThan(streamId, 1);
        var headers = new List<(string Name, string Value)>(response.Headers.Count + 1)
        {
            (":status", response.StatusCode.ToString(CultureInfo.InvariantCulture)),
        };
        foreach (var (rawName, value) in response.Headers)
        {
            var name = rawName.ToLowerInvariant();
            if (name.Length == 0 || name[0] == ':' || ForbiddenResponseHeaders.Contains(name))
            {
                continue;
            }

            if (name == "te" && !string.Equals(value.Trim(), "trailers", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            headers.Add((name, value));
        }

        var block = HpackEncoder.Encode(headers);
        var body = response.Body.Raw;
        var maxFrame = Math.Max(1, Math.Min(_request.PeerMaxFrameSize, _options.MaxFrameBytes));
        var output = new List<byte>(block.Length + body.Length + 64);

        var first = Math.Min(block.Length, maxFrame);
        var endHeaders = first == block.Length;
        var endStream = body.IsEmpty;
        Http2FrameWriter.Append(
            output,
            Http2Frame.TypeHeaders,
            (byte)((endHeaders ? Http2Frame.FlagEndHeaders : 0) | (endStream ? Http2Frame.FlagEndStream : 0)),
            streamId,
            block.AsSpan(0, first));
        var offset = first;
        while (offset < block.Length)
        {
            var count = Math.Min(maxFrame, block.Length - offset);
            var last = offset + count == block.Length;
            Http2FrameWriter.Append(
                output,
                Http2Frame.TypeContinuation,
                last ? Http2Frame.FlagEndHeaders : (byte)0,
                streamId,
                block.AsSpan(offset, count));
            offset += count;
        }

        offset = 0;
        while (offset < body.Length)
        {
            var count = Math.Min(maxFrame, body.Length - offset);
            var last = offset + count == body.Length;
            Http2FrameWriter.Append(
                output,
                Http2Frame.TypeData,
                last ? Http2Frame.FlagEndStream : (byte)0,
                streamId,
                body.Span.Slice(offset, count));
            offset += count;
        }

        return [.. output];
    }

    private static byte[] BuildRstStreamFrame(int streamId, uint errorCode)
    {
        ReadOnlySpan<byte> payload =
        [
            (byte)(errorCode >> 24),
            (byte)(errorCode >> 16),
            (byte)(errorCode >> 8),
            (byte)errorCode,
        ];
        var output = new List<byte>(Http2Frame.HeaderLength + 4);
        Http2FrameWriter.Append(output, Http2Frame.TypeRstStream, 0, streamId, payload);
        return [.. output];
    }
}
