namespace NetLens.UI;

using NetLens.Kernel.Models;

/// <summary>过滤表达式构造（纯函数）：把应用名 / 协议枚举拼成显示过滤器与事务过滤器都能识别的表达式。</summary>
internal static class FilterExpressionBuilder
{
    /// <summary>按应用名筛选：<c>app.name == "chrome.exe"</c>（引号与反斜杠按显示过滤器词法转义）。</summary>
    /// <param name="appName">应用进程名（菜单里的「应用」列文本）。</param>
    public static string ByApp(string appName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appName);
        return $"app.name == \"{EscapeString(appName.Trim())}\"";
    }

    /// <summary>协议枚举 → 过滤表达式关键字（布尔协议字段，如 <c>http</c> / <c>http2</c> / <c>tls</c> / <c>websocket</c>）。</summary>
    /// <param name="protocol">应用层协议枚举。</param>
    /// <returns>协议关键字；未识别返回 <c>null</c>。</returns>
    public static string? ProtocolKeyword(ProtocolId protocol) => protocol switch
    {
        ProtocolId.Unknown => null,
        ProtocolId.Ethernet => "eth",
        ProtocolId.Ipv4 => "ip",
        ProtocolId.Ipv6 => "ipv6",
        ProtocolId.Arp => "arp",
        ProtocolId.Icmp => "icmp",
        ProtocolId.Icmpv6 => "icmpv6",
        ProtocolId.Tcp => "tcp",
        ProtocolId.Udp => "udp",
        ProtocolId.Dns => "dns",
        ProtocolId.Tls => "tls",
        ProtocolId.Quic => "quic",
        ProtocolId.Http1 => "http",
        ProtocolId.Http2 => "http2",
        ProtocolId.Http3 => "http3",
        ProtocolId.WebSocket => "websocket",
        _ => protocol.ToString().ToLowerInvariant(),
    };

    /// <summary>显示过滤器字符串字面量转义：反斜杠与双引号前加 <c>\</c>（与 <c>DisplayFilterLexer.ReadString</c> 对应）。</summary>
    /// <param name="value">原始字符串。</param>
    internal static string EscapeString(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
