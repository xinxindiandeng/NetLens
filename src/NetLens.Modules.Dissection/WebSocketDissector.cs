namespace NetLens.Modules.Dissection;

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// WebSocket 帧解析器：FIN/RSV/opcode/长度/掩码、控制帧关闭码，一个包内可含多帧。
/// ponytail: 只解析完全落在本包内的帧；跨包大帧按数据展示，消息级重组由 Flows 的 WebSocketMessageAssembler 负责。
/// </summary>
public sealed class WebSocketDissector : IDissector
{
    private const int MaxFramesPerPacket = 32;
    private const int MaxPreviewBytes = 256;
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.WebSocket;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("WebSocket", "websocket", ProtocolLayer.Application, 90);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) => TransportFormat.LooksLikeWebSocketFrame(context.Slice);

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var slice = context.Slice;
        var fields = new List<FieldNode>(16);
        var summaries = new List<string>(4);
        var pos = 0;
        var complete = true;
        while (pos < slice.Length && summaries.Count < MaxFramesPerPacket)
        {
            var remaining = slice[pos..];
            TransportFormat.TryReadWebSocketFrameLength(remaining, out var headerLength, out var payloadLength);
            if (headerLength + payloadLength > remaining.Length)
            {
                complete = false;
                break;
            }

            summaries.Add(ParseFrame(remaining, context.Offset + pos, fields));
            pos += headerLength + payloadLength;
        }

        var summary = summaries.Count == 0 ? "WebSocket 帧" : string.Join(" + ", summaries);
        var node = new ProtocolNode(ProtocolId.WebSocket, "websocket", "WebSocket", context.Offset, pos, summary, fields);
        return new DissectionResult(node, NextOffset: context.Offset + pos, IsComplete: complete);
    }

    private static string ParseFrame(ReadOnlySpan<byte> frame, int offset, List<FieldNode> fields)
    {
        TransportFormat.TryReadWebSocketFrameLength(frame, out var headerLength, out var payloadLength);
        var first = frame[0];
        var fin = (first & 0x80) != 0;
        var opcode = (byte)(first & 0x0F);
        var masked = (frame[1] & 0x80) != 0;

        fields.Add(new FieldNode("websocket.fin", "FIN", offset, 1, FieldType.Boolean, fin, fin ? "1" : "0"));
        fields.Add(new FieldNode("websocket.opcode", "Opcode", offset, 1, FieldType.UInt8, opcode, DescribeOpcode(opcode)));
        fields.Add(new FieldNode("websocket.masked", "Masked", offset + 1, 1, FieldType.Boolean, masked, masked ? "1" : "0"));
        fields.Add(new FieldNode("websocket.payload_length", "载荷长度", offset + 1, headerLength - 1, FieldType.UInt32, payloadLength, payloadLength.ToString(CultureInfo.InvariantCulture)));

        var name = DescribeName(opcode);
        switch (opcode)
        {
            case 0x1:
                if (TryReadText(frame, headerLength, payloadLength, masked, out var text))
                {
                    fields.Add(new FieldNode("websocket.text", "文本", offset + headerLength, payloadLength, FieldType.String, text, Truncate(text)));
                }

                return $"{name} {payloadLength} B";
            case 0x8:
                if (payloadLength < 2)
                {
                    return name;
                }

                var code = BinaryPrimitives.ReadUInt16BigEndian(ReadPayload(frame, headerLength, payloadLength, 2, masked));
                fields.Add(new FieldNode("websocket.close_code", "关闭码", offset + headerLength, 2, FieldType.UInt16, code, code.ToString(CultureInfo.InvariantCulture)));
                if (payloadLength > 2 && TryReadText(frame, headerLength + 2, payloadLength - 2, masked, out var reason))
                {
                    fields.Add(new FieldNode("websocket.close_reason", "关闭原因", offset + headerLength + 2, payloadLength - 2, FieldType.String, reason, Truncate(reason)));
                }

                return $"{name} {code}";
            case 0x2:
                var preview = HexPreview(ReadPayload(frame, headerLength, payloadLength, 32, masked)) + (payloadLength > 32 ? "…" : string.Empty);
                fields.Add(new FieldNode("websocket.payload", "载荷", offset + headerLength, payloadLength, FieldType.Bytes, null, preview));
                return $"{name} {payloadLength} B";
            default:
                return $"{name} {payloadLength} B";
        }
    }

    private static string DescribeOpcode(byte opcode) => opcode switch
    {
        0x0 => "Continuation (0)",
        0x1 => "Text (1)",
        0x2 => "Binary (2)",
        0x8 => "Close (8)",
        0x9 => "Ping (9)",
        0xA => "Pong (10)",
        _ => opcode.ToString(CultureInfo.InvariantCulture),
    };

    private static string DescribeName(byte opcode) => opcode switch
    {
        0x0 => "Continuation",
        0x1 => "Text",
        0x2 => "Binary",
        0x8 => "Close",
        0x9 => "Ping",
        0xA => "Pong",
        _ => $"Opcode {opcode}",
    };

    /// <summary>解出载荷前 <paramref name="count"/> 字节（客户端掩码帧按掩码键还原）。</summary>
    private static byte[] ReadPayload(ReadOnlySpan<byte> frame, int payloadStart, int payloadLength, int count, bool masked)
    {
        var length = Math.Min(payloadLength, count);
        var result = new byte[length];
        if (!masked)
        {
            frame.Slice(payloadStart, length).CopyTo(result);
            return result;
        }

        var mask = frame.Slice(payloadStart - 4, 4);
        for (var i = 0; i < length; i++)
        {
            result[i] = (byte)(frame[payloadStart + i] ^ mask[i & 3]);
        }

        return result;
    }

    private static bool TryReadText(ReadOnlySpan<byte> frame, int payloadStart, int payloadLength, bool masked, out string text)
    {
        if (payloadLength == 0)
        {
            text = string.Empty;
            return true;
        }

        try
        {
            text = StrictUtf8.GetString(ReadPayload(frame, payloadStart, payloadLength, MaxPreviewBytes, masked));
            return true;
        }
        catch (DecoderFallbackException)
        {
            text = string.Empty;
            return false;
        }
    }

    private static string Truncate(string text) => text.Length <= 64 ? text : string.Concat(text.AsSpan(0, 64), "…");

    private static string HexPreview(byte[] bytes) => Convert.ToHexString(bytes);
}
