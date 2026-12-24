namespace NetLens.Modules.Rules;

using System.Globalization;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// HTTP/1.x 分帧修复器（Order=100，主文档 §13.4.2）：重写 <c>Content-Length</c>、修复 <c>Transfer-Encoding: chunked</c>
/// 的分块长度、删除与 <c>Content-Length</c> 冲突的 <c>Transfer-Encoding</c>；不可带 body 的方法却声明非零
/// <c>Content-Length</c> 时产出 Error <c>MOD.HTTP_FRAMING_INVALID</c>。
/// </summary>
public sealed class Http1Repairer : IProtocolRepairer
{
    private static readonly string[] BodylessMethods = ["GET", "HEAD", "TRACE"];

    /// <summary>构造 HTTP/1.x 修复器。</summary>
    /// <param name="preferChunkedOnUnknownLength">缺少 Content-Length 且已有 body 时是否补 <c>Transfer-Encoding: chunked</c>（默认 false）。</param>
    public Http1Repairer(bool preferChunkedOnUnknownLength = false)
    {
        PreferChunkedOnUnknownLength = preferChunkedOnUnknownLength;
    }

    /// <inheritdoc />
    public string Id => "Http1Repairer";

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Http1;

    /// <inheritdoc />
    public int Order => 100;

    /// <summary>未知长度时是否优先补 chunked。</summary>
    public bool PreferChunkedOnUnknownLength { get; }

    /// <inheritdoc />
    public bool CanRepair(in RepairContext ctx)
    {
        if (!ctx.Options.FixHttpFraming || !FrameLayout.TryParse(ctx.MutableFrame, out var layout))
        {
            return false;
        }

        return FrameLayout.IsHttp1(layout.Payload(ctx.MutableFrame));
    }

    /// <inheritdoc />
    public RepairResult Repair(in RepairContext ctx)
    {
        if (!FrameLayout.TryParse(ctx.MutableFrame, out var layout))
        {
            return RepairResult.Unchanged();
        }

        var payload = layout.Payload(ctx.MutableFrame);
        var headerEnd = payload.IndexOf("\r\n\r\n"u8);
        if (headerEnd < 0)
        {
            return RepairResult.Unchanged();
        }

        var headerText = Encoding.Latin1.GetString(payload[..headerEnd]);
        var body = payload[(headerEnd + 4)..];
        var lines = headerText.Split("\r\n").ToList();
        if (lines.Count == 0 || lines[0].Length == 0)
        {
            return RepairResult.Unchanged();
        }

        var method = MethodOf(lines[0]);
        var contentLengthIndex = -1;
        var contentLength = -1;
        var transferEncoding = new List<int>();
        for (var i = 1; i < lines.Count; i++)
        {
            var colon = lines[i].IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            var name = lines[i][..colon].Trim();
            var value = lines[i][(colon + 1)..].Trim();
            if (string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                contentLengthIndex = i;
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out contentLength))
                {
                    contentLength = -1;
                }
            }
            else if (string.Equals(name, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
            {
                transferEncoding.Add(i);
            }
        }

        if (method is not null
            && Array.Exists(BodylessMethods, candidate => string.Equals(candidate, method, StringComparison.OrdinalIgnoreCase))
            && contentLength > 0)
        {
            return RepairResult.Issue(
                ModificationIssueSeverity.Error,
                Id,
                "MOD.HTTP_FRAMING_INVALID",
                $"方法 {method} 不可携带 body，却声明了非零 Content-Length: {contentLength}。",
                "清除 Content-Length 或改用可携带 body 的方法。");
        }

        var changed = false;
        if (contentLengthIndex >= 0 && transferEncoding.Count > 0)
        {
            for (var i = transferEncoding.Count - 1; i >= 0; i--)
            {
                lines.RemoveAt(transferEncoding[i]);
            }

            transferEncoding.Clear();
            changed = true;
        }

        byte[] newBody = body.ToArray();
        if (transferEncoding.Count > 0)
        {
            if (!IsValidChunked(body))
            {
                var raw = DecodeChunkedLenient(body);
                newBody = EncodeSingleChunk(raw);
                changed = true;
            }
        }
        else if (contentLengthIndex >= 0)
        {
            if (contentLength != body.Length)
            {
                lines[contentLengthIndex] = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Content-Length: {body.Length}");
                changed = true;
            }
        }
        else if (PreferChunkedOnUnknownLength && body.Length > 0)
        {
            lines.Add("Transfer-Encoding: chunked");
            newBody = EncodeSingleChunk(body);
            changed = true;
        }

        if (!changed)
        {
            return RepairResult.Unchanged();
        }

        var headerBytes = Encoding.Latin1.GetBytes(string.Join("\r\n", lines) + "\r\n\r\n");
        var frame = new byte[layout.PayloadOffset + headerBytes.Length + newBody.Length];
        ctx.MutableFrame[..layout.PayloadOffset].CopyTo(frame);
        headerBytes.CopyTo(frame, layout.PayloadOffset);
        newBody.CopyTo(frame, layout.PayloadOffset + headerBytes.Length);
        return new RepairResult(frame, [], [Id]);
    }

    private static string? MethodOf(string startLine)
    {
        if (startLine.StartsWith("HTTP/1.", StringComparison.Ordinal))
        {
            return null;
        }

        var space = startLine.IndexOf(' ', StringComparison.Ordinal);
        return space <= 0 ? null : startLine[..space];
    }

    private static bool IsValidChunked(ReadOnlySpan<byte> body)
    {
        var pos = 0;
        while (true)
        {
            var lineEnd = body[pos..].IndexOf("\r\n"u8);
            if (lineEnd < 0)
            {
                return false;
            }

            var size = ParseChunkSize(body.Slice(pos, lineEnd));
            if (size < 0)
            {
                return false;
            }

            pos += lineEnd + 2;
            if (size == 0)
            {
                while (true)
                {
                    var trailerEnd = body[pos..].IndexOf("\r\n"u8);
                    if (trailerEnd < 0)
                    {
                        return false;
                    }

                    var trailer = body.Slice(pos, trailerEnd);
                    pos += trailerEnd + 2;
                    if (trailer.Length == 0)
                    {
                        return pos == body.Length;
                    }
                }
            }

            if (pos + size > body.Length)
            {
                return false;
            }

            pos += size;
            if (pos + 2 > body.Length || body[pos] != (byte)'\r' || body[pos + 1] != (byte)'\n')
            {
                return false;
            }

            pos += 2;
        }
    }

    private static byte[] DecodeChunkedLenient(ReadOnlySpan<byte> body)
    {
        var data = new List<byte>(body.Length);
        var pos = 0;
        while (pos < body.Length)
        {
            var lineEnd = body[pos..].IndexOf("\r\n"u8);
            if (lineEnd < 0)
            {
                data.AddRange(body[pos..].ToArray());
                break;
            }

            var size = ParseChunkSize(body.Slice(pos, lineEnd));
            if (size < 0)
            {
                data.AddRange(body[pos..].ToArray());
                break;
            }

            pos += lineEnd + 2;
            if (size == 0)
            {
                break;
            }

            if (pos + size + 2 <= body.Length
                && body[pos + size] == (byte)'\r'
                && body[pos + size + 1] == (byte)'\n')
            {
                data.AddRange(body.Slice(pos, size).ToArray());
                pos += size + 2;
                continue;
            }

            // 声明长度与实际不符：取到结束标记 "\r\n0\r\n\r\n" 之前的全部字节作为本块数据。
            var rest = body[pos..];
            var terminator = rest.IndexOf("\r\n0\r\n\r\n"u8);
            if (terminator >= 0)
            {
                data.AddRange(rest[..terminator].ToArray());
            }
            else
            {
                data.AddRange(rest.ToArray());
            }

            break;
        }

        return [.. data];
    }

    private static byte[] EncodeSingleChunk(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0)
        {
            return "0\r\n\r\n"u8.ToArray();
        }

        var prefix = Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{data.Length:X}\r\n"));
        var result = new byte[prefix.Length + data.Length + 7];
        prefix.CopyTo(result, 0);
        data.CopyTo(result.AsSpan(prefix.Length));
        "\r\n0\r\n\r\n"u8.CopyTo(result.AsSpan(prefix.Length + data.Length));
        return result;
    }

    private static int ParseChunkSize(ReadOnlySpan<byte> line)
    {
        var semi = line.IndexOf((byte)';');
        if (semi >= 0)
        {
            line = line[..semi];
        }

        line = line.Trim(" \t"u8);
        if (line.Length == 0 || line.Length > 8)
        {
            return -1;
        }

        var value = 0;
        foreach (var b in line)
        {
            int digit;
            if (b is >= (byte)'0' and <= (byte)'9')
            {
                digit = b - '0';
            }
            else if (b is >= (byte)'a' and <= (byte)'f')
            {
                digit = b - 'a' + 10;
            }
            else if (b is >= (byte)'A' and <= (byte)'F')
            {
                digit = b - 'A' + 10;
            }
            else
            {
                return -1;
            }

            value = (value * 16) + digit;
        }

        return value;
    }
}
