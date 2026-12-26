namespace NetLens.Modules.Knowledge;

using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 包特性目录（§14.4）：基于包记录的确定性规则匹配（协议 / 专家信息 / 标签 / 载荷特征 / HTTP 事务状态码），
/// 输出带证据与置信度的 <see cref="TraitMatch"/>；不依赖 AI 模块。
/// </summary>
public sealed class PacketTraitCatalog : IPackTraitCatalog
{
    private const int MaxPayloadScanBytes = 8192;
    private readonly ISessionStore? _store;
    private readonly IReadOnlyList<PacketTrait> _all;
    private readonly Dictionary<string, PacketTrait> _traitsById;
    private readonly List<Rule> _rules;

    /// <summary>创建特性目录。</summary>
    /// <param name="store">会话存储（用于按包 ID 匹配；缺省时该重载返回空列表）。</param>
    public PacketTraitCatalog(ISessionStore? store = null)
    {
        _store = store;
        _all = [.. KnowledgeData.Shared.Traits];
        _traitsById = _all.ToDictionary(t => t.Id, StringComparer.Ordinal);
        _rules = BuildRules();
    }

    /// <inheritdoc />
    public IReadOnlyList<PacketTrait> All => _all;

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<TraitMatch>> MatchAsync(long packetId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_store is null)
        {
            return [];
        }

        var packet = await _store.GetPacketAsync(packetId, ct).ConfigureAwait(false);
        return packet is null
            ? []
            : await MatchAsync(packet, null, null, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<TraitMatch>> MatchAsync(
        PacketRecord packet,
        DissectedPacket? dissection,
        Exchange? exchange,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(packet);
        ct.ThrowIfCancellationRequested();
        var matches = new List<TraitMatch>();
        foreach (var rule in _rules)
        {
            var match = rule.Match(packet, exchange);
            if (match is not null)
            {
                matches.Add(match);
            }
        }

        matches.Sort(static (left, right) =>
        {
            var byConfidence = right.Confidence.CompareTo(left.Confidence);
            return byConfidence != 0 ? byConfidence : string.CompareOrdinal(left.Trait.Id, right.Trait.Id);
        });
        return ValueTask.FromResult<IReadOnlyList<TraitMatch>>(matches);
    }

    private List<Rule> BuildRules()
    {
        var rules = new List<Rule>();
        void Add(string traitId, Func<PacketRecord, Exchange?, TraitMatch?> match)
        {
            if (_traitsById.ContainsKey(traitId))
            {
                rules.Add(new Rule(traitId, match));
            }
        }

        Add("trait.tcp.stream", (packet, _) => packet.TopProtocol == ProtocolId.Tcp
            ? Create("trait.tcp.stream", 0.9, "最外层协议为 TCP（面向连接字节流）", "field", "tcp.protocol")
            : null);
        Add("trait.tcp.rst", (packet, _) => packet.TopProtocol == ProtocolId.Tcp
            && (HasExpert(packet, "rst") || HasExpert(packet, "reset") || HasTag(packet, "rst", "reset"))
            ? Create("trait.tcp.rst", 0.85, "专家信息或标签提示连接被重置（RST）", "expert", "tcp.flags.rst")
            : null);
        Add("trait.tcp.retransmission", (packet, _) => HasExpert(packet, "retrans") || HasTag(packet, "retransmission", "retrans")
            ? Create("trait.tcp.retransmission", 0.85, "专家信息或标签提示重传", "expert", "tcp.analysis.retransmission")
            : null);
        Add("trait.tcp.zero_window", (packet, _) => HasExpert(packet, "zero window") || HasExpert(packet, "zerowindow") || HasTag(packet, "zero_window")
            ? Create("trait.tcp.zero_window", 0.8, "接收窗口为 0（ZeroWindow）", "expert", "tcp.window_size")
            : null);
        Add("trait.udp.datagram", (packet, _) => packet.TopProtocol == ProtocolId.Udp
            ? Create("trait.udp.datagram", 0.9, "最外层协议为 UDP（无连接数据报）", "field", "udp.protocol")
            : null);
        Add("trait.arp.gratuitous", (packet, _) => packet.TopProtocol == ProtocolId.Arp
            ? Create("trait.arp.gratuitous", 0.85, "ARP 地址解析报文", "field", "arp.protocol")
            : null);
        Add("trait.tls.client_hello_sni", (packet, _) =>
        {
            if (packet.AppProtocol != ProtocolId.Tls)
            {
                return null;
            }

            var span = PayloadSpan(packet);
            var isClientHello = span.Length > 5 && span[0] == 0x16 && span[5] == 0x01;
            var isTlsPort = IsTlsPort(packet);
            return isClientHello || isTlsPort
                ? Create("trait.tls.client_hello_sni", isClientHello ? 0.9 : 0.7, isClientHello ? "TLS 握手 ClientHello 记录" : "TLS 应用协议（常见 443 端口）", "field", "tls.handshake.type")
                : null;
        });
        Add("trait.tls.alert", (packet, _) =>
        {
            var span = PayloadSpan(packet);
            return packet.AppProtocol == ProtocolId.Tls && span.Length > 0 && span[0] == 0x15
                ? Create("trait.tls.alert", 0.95, "TLS 记录类型 21（Alert）", "field", "tls.record.content_type")
                : null;
        });
        Add("trait.http.chunked", (packet, _) =>
            packet.AppProtocol == ProtocolId.Http1 && PayloadText(packet).Contains("Transfer-Encoding: chunked", StringComparison.OrdinalIgnoreCase)
                ? Create("trait.http.chunked", 0.9, "响应头包含 Transfer-Encoding: chunked", "field", "http.transfer_encoding")
                : null);
        Add("trait.http.keepalive", (packet, _) =>
            packet.AppProtocol == ProtocolId.Http1 && PayloadText(packet).Contains("Connection: keep-alive", StringComparison.OrdinalIgnoreCase)
                ? Create("trait.http.keepalive", 0.85, "请求 / 响应头包含 Connection: keep-alive", "field", "http.connection")
                : null);
        Add("trait.http.status_5xx", (packet, exchange) =>
        {
            if (packet.AppProtocol != ProtocolId.Http1)
            {
                return null;
            }

            var status = exchange?.Response?.StatusCode ?? ParseHttpStatus(PayloadText(packet));
            return status is >= 500 and <= 599
                ? Create("trait.http.status_5xx", 0.95, $"HTTP 响应状态码为 {status}", "field", "http.response.code")
                : null;
        });
        Add("trait.dns.query", (packet, _) => packet.AppProtocol == ProtocolId.Dns
            ? Create("trait.dns.query", 0.9, "应用层协议为 DNS", "field", "dns.protocol")
            : null);
        Add("trait.websocket.frame", (packet, _) => packet.AppProtocol == ProtocolId.WebSocket
            ? Create("trait.websocket.frame", 0.9, "应用层协议为 WebSocket", "field", "websocket.protocol")
            : null);
        return rules;
    }


    private TraitMatch? Create(string traitId, double confidence, string summary, string evidenceKind, string evidenceValue) =>
        _traitsById.TryGetValue(traitId, out var trait)
            ? new TraitMatch(trait, confidence, summary, new KnowledgeEvidenceRef(evidenceKind, evidenceValue))
            : null;

    private static ReadOnlySpan<byte> PayloadSpan(PacketRecord packet)
    {
        if (packet.Buffer is null)
        {
            return [];
        }

        var span = packet.Buffer.Memory.Span;
        return span.Length > MaxPayloadScanBytes ? span[..MaxPayloadScanBytes] : span;
    }

    private static string PayloadText(PacketRecord packet)
    {
        var span = PayloadSpan(packet);
        return span.IsEmpty ? string.Empty : Encoding.ASCII.GetString(span);
    }

    private static bool HasExpert(PacketRecord packet, string keyword) =>
        packet.Experts.Any(expert =>
            expert.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || (expert.Summary?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false));

    private static bool HasTag(PacketRecord packet, params string[] tags) =>
        packet.Tags.Any(tag => tags.Any(expected => string.Equals(tag, expected, StringComparison.OrdinalIgnoreCase)));

    private static bool IsTlsPort(PacketRecord packet)
    {
        if (packet.FlowKey is not { } flow)
        {
            return false;
        }

        return flow.SrcPort is 443 or 8443 || flow.DstPort is 443 or 8443;
    }

    private static int ParseHttpStatus(string payload)
    {
        if (!payload.StartsWith("HTTP/1.", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var lineEnd = payload.IndexOf('\n');
        var line = lineEnd >= 0 ? payload[..lineEnd] : payload;
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && int.TryParse(parts[1], out var status) ? status : 0;
    }

    private sealed record Rule(string TraitId, Func<PacketRecord, Exchange?, TraitMatch?> Match);
}
