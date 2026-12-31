namespace NetLens.Services.Query;

using System.Globalization;
using NetLens.Kernel.Models;

/// <summary>
/// 单包列表摘要（从解析结果提取，用于列表列补齐）：HTTP 摘要（HTTP/1.x 与 HTTP/2）、TLS SNI、DNS 查询名、
/// 非流包端点（ARP / ICMP 等无 5 元组流的帧）与信息列文本（取解析树最具体协议节点的摘要）。
/// 无解析结果或无对应字段时各字段为 <c>null</c>（不伪造）。
/// </summary>
/// <param name="Http">HTTP 摘要（非 HTTP 或未解析时为 <c>null</c>）。</param>
/// <param name="ServerName">TLS SNI（Client Hello 携带时）。</param>
/// <param name="DnsQuery">DNS 查询名（问题段首条）。</param>
/// <param name="SrcIp">源 IP（IP 头或 ARP 发送方协议地址）。</param>
/// <param name="DstIp">目的 IP（IP 头或 ARP 目标协议地址）。</param>
/// <param name="SrcPort">源端口（TCP / UDP）。</param>
/// <param name="DstPort">目的端口（TCP / UDP）。</param>
/// <param name="Info">信息列文本（解析树最深节点的摘要，如 <c>GET / HTTP/1.1</c>、<c>443 → 52114 [PSH, ACK] Seq=1 …</c>）。</param>
public sealed record PacketRowSummary(
    HttpPacketSummary? Http,
    string? ServerName,
    string? DnsQuery,
    string? SrcIp,
    string? DstIp,
    int? SrcPort,
    int? DstPort,
    string? Info)
{
    /// <summary>空摘要（无解析结果时使用）。</summary>
    public static PacketRowSummary Empty { get; } = new(null, null, null, null, null, null, null, null);
}

/// <summary>从 <see cref="DissectedPacket"/> 提取列表摘要的纯函数。</summary>
public static class PacketRowSummaryReader
{
    /// <summary>提取列表摘要；解析结果为空时返回 <see cref="PacketRowSummary.Empty"/>。</summary>
    /// <param name="dissection">单包解析结果（可空）。</param>
    public static PacketRowSummary Read(DissectedPacket? dissection)
    {
        if (dissection is null)
        {
            return PacketRowSummary.Empty;
        }

        string? serverName = null;
        string? dnsQuery = null;
        string? srcIp = null;
        string? dstIp = null;
        int? srcPort = null;
        int? dstPort = null;
        string? info = null;
        foreach (var node in dissection.Walk())
        {
            foreach (var field in node.Fields)
            {
                switch (field.FilterName)
                {
                    case "ip.src" or "ipv6.src" or "arp.src.proto_ipv4":
                        srcIp ??= Text(field);
                        break;
                    case "ip.dst" or "ipv6.dst" or "arp.dst.proto_ipv4":
                        dstIp ??= Text(field);
                        break;
                    case "tcp.srcport" or "udp.srcport":
                        srcPort ??= Port(field);
                        break;
                    case "tcp.dstport" or "udp.dstport":
                        dstPort ??= Port(field);
                        break;
                    case "tls.handshake.extensions_server_name":
                        serverName ??= Text(field);
                        break;
                    case "dns.qry.name":
                        dnsQuery ??= Text(field);
                        break;
                }
            }

            // 深度优先先序遍历：后出现的节点更具体，最后一个非空摘要即最具体协议的信息。
            if (!string.IsNullOrWhiteSpace(node.Summary))
            {
                info = node.Summary.Trim();
            }
        }

        return new PacketRowSummary(
            HttpPacketSummaryReader.Read(dissection),
            serverName,
            dnsQuery,
            srcIp,
            dstIp,
            srcPort,
            dstPort,
            info);
    }

    private static string? Text(FieldNode field)
    {
        var text = field.Value?.ToString();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static int? Port(FieldNode field)
    {
        if (field.Value is int intValue && intValue is >= 0 and <= 65535)
        {
            return intValue;
        }

        return int.TryParse(field.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)
            && port is >= 0 and <= 65535
                ? port
                : null;
    }
}
