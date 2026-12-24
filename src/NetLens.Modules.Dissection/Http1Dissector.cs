namespace NetLens.Modules.Dissection;

using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>HTTP/1.x 文本报文解析器：请求行/状态行 + 头部字段（不解析消息体）。</summary>
public sealed class Http1Dissector : IDissector
{
    private const int MaxHeaderBytes = 64 * 1024;

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Http1;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("Hypertext Transfer Protocol", "http", ProtocolLayer.Application, 80, DefaultPorts: [80, 8000, 8080, 3128, 8888]);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) =>
        context.Length > 0 && (StartsWithHttpResponse(context.Slice) || StartsWithHttpMethod(context.Slice));

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var max = Math.Min(context.Length, MaxHeaderBytes);
        var text = Encoding.Latin1.GetString(context.Slice[..max]);
        var headerEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        var head = headerEnd >= 0 ? text[..headerEnd] : text;
        var lines = head.Split("\r\n");
        var firstLine = lines[0];
        var fields = new List<FieldNode>(8);
        var summary = ParseStartLine(firstLine, context.Offset, fields);
        ParseHeaders(lines, context.Offset, fields);
        var length = headerEnd >= 0 ? Math.Min(headerEnd + 4, context.Length) : max;
        // WS/SSE 也是 HTTP/1.1 文本，只能在头部特征上区分：Upgrade 握手 / event-stream 响应。
        var (protocol, name, description) = head.Contains("upgrade: websocket", StringComparison.OrdinalIgnoreCase)
            ? (ProtocolId.WebSocket, "websocket", "WebSocket 握手（HTTP Upgrade）")
            : head.Contains("content-type: text/event-stream", StringComparison.OrdinalIgnoreCase)
                ? (ProtocolId.Sse, "sse", "Server-Sent Events")
                : (ProtocolId.Http1, "http", "Hypertext Transfer Protocol");
        var node = new ProtocolNode(protocol, name, description, context.Offset, length, summary, fields);
        return DissectionResult.Terminal(node);
    }

    private static string ParseStartLine(string line, int offset, List<FieldNode> fields)
    {
        if (line.StartsWith("HTTP/", StringComparison.Ordinal))
        {
            var parts = line.Split(' ', 3);
            var version = parts.Length > 0 ? parts[0] : string.Empty;
            var code = parts.Length > 1 ? parts[1] : string.Empty;
            var phrase = parts.Length > 2 ? parts[2] : string.Empty;
            fields.Add(new FieldNode("http.response.version", "版本", offset, version.Length, FieldType.String, version, version));
            fields.Add(new FieldNode("http.response.code", "状态码", offset, code.Length, FieldType.UInt16, code, code));
            fields.Add(new FieldNode("http.response.phrase", "原因短语", offset, phrase.Length, FieldType.String, phrase, phrase));
            return $"HTTP/1.x {code} {phrase}".TrimEnd();
        }

        var requestParts = line.Split(' ', 3);
        var method = requestParts.Length > 0 ? requestParts[0] : string.Empty;
        var uri = requestParts.Length > 1 ? requestParts[1] : string.Empty;
        var requestVersion = requestParts.Length > 2 ? requestParts[2] : string.Empty;
        fields.Add(new FieldNode("http.request.method", "方法", offset, method.Length, FieldType.String, method, method));
        fields.Add(new FieldNode("http.request.uri", "请求 URI", offset, uri.Length, FieldType.String, uri, uri));
        fields.Add(new FieldNode("http.request.version", "版本", offset, requestVersion.Length, FieldType.String, requestVersion, requestVersion));
        return $"{method} {uri} {requestVersion}".TrimEnd();
    }

    private static void ParseHeaders(string[] lines, int offset, List<FieldNode> fields)
    {
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            var filterName = name.ToLowerInvariant() switch
            {
                "host" => "http.host",
                "content-type" => "http.content_type",
                "content-length" => "http.content_length",
                "user-agent" => "http.user_agent",
                _ => "http.header",
            };
            fields.Add(new FieldNode(filterName, name, offset, line.Length, FieldType.String, value, $"{name}: {value}"));
        }
    }

    private static bool StartsWithHttpResponse(ReadOnlySpan<byte> payload) =>
        payload.Length >= 5 && payload[..5].SequenceEqual("HTTP/"u8);

    private static bool StartsWithHttpMethod(ReadOnlySpan<byte> payload) =>
        payload.StartsWith("GET "u8) || payload.StartsWith("POST "u8) || payload.StartsWith("PUT "u8) ||
        payload.StartsWith("DELETE "u8) || payload.StartsWith("HEAD "u8) || payload.StartsWith("OPTIONS "u8) ||
        payload.StartsWith("PATCH "u8) || payload.StartsWith("CONNECT "u8) || payload.StartsWith("TRACE "u8);
}
