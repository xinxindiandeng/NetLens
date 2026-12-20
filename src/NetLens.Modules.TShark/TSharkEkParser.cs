namespace NetLens.Modules.TShark;

using System.Text.Json;
using NetLens.Kernel.Models;

/// <summary>tshark EK JSON 解析出的一层协议（字段已扁平化为显示过滤器键 → 文本值）。</summary>
/// <param name="FilterName">显示过滤器前缀（EK <c>layers</c> 的属性名，如 <c>ip</c>/<c>tcp</c>/<c>mqtt</c>）。</param>
/// <param name="DisplayName">中文/规范显示名。</param>
/// <param name="Protocol">映射到 NetLens 的协议标识（未知扩展协议记 <see cref="ProtocolId.Custom"/>）。</param>
/// <param name="Summary">单行摘要。</param>
/// <param name="Fields">字段列表（值保留 tshark 文本表示，不猜测数值类型）。</param>
public sealed record TSharkLayer(
    string FilterName,
    string DisplayName,
    ProtocolId Protocol,
    string Summary,
    IReadOnlyList<FieldNode> Fields);

/// <summary>tshark EK 输出解析器：把 <c>tshark -T ek</c> 的 JSON 行转换为按层顺序排列的 <see cref="TSharkLayer"/> 列表。</summary>
/// <remarks>
/// 输出格式（每行一个 JSON 对象）：首行为索引行 <c>{"index":{...}}</c>，随后是数据行
/// <c>{"timestamp":"...","layers":{"frame":{...},"eth":{...},"ip":{...},...}}</c>。
/// 解析器只取第一条含 <c>layers</c> 的数据行（兜底解析每帧只写一个包进临时 pcap），
/// 跳过 <c>frame</c> 与下划线开头的私有层（如 <c>_ws.malformed</c>），字段名保持 EK 原样。
/// </remarks>
public static class TSharkEkParser
{
    /// <summary>解析 tshark 标准输出。</summary>
    /// <param name="standardOutput">标准输出全文（多行）。</param>
    /// <param name="layers">成功时输出协议层列表（帧顺序，已跳过 frame/私有层）。</param>
    /// <param name="error">失败原因（中文）。</param>
    /// <returns>解析出至少一层协议返回 <c>true</c>。</returns>
    public static bool TryParse(string? standardOutput, out IReadOnlyList<TSharkLayer> layers, out string? error)
    {
        layers = Array.Empty<TSharkLayer>();
        error = null;
        if (string.IsNullOrWhiteSpace(standardOutput))
        {
            error = "tshark 未输出任何 EK JSON";
            return false;
        }

        foreach (var rawLine in standardOutput.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] != '{')
            {
                continue;
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(line);
            }
            catch (JsonException)
            {
                // 跳过非 JSON 行（如 tshark 警告）；若全部行都无法解析，下面统一报错。
                continue;
            }

            using (document)
            {
                if (!document.RootElement.TryGetProperty("layers", out var layersElement) || layersElement.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var parsed = new List<TSharkLayer>();
                foreach (var layerProperty in layersElement.EnumerateObject())
                {
                    if (string.Equals(layerProperty.Name, "frame", StringComparison.OrdinalIgnoreCase) ||
                        layerProperty.Name.StartsWith('_') ||
                        layerProperty.Value.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var fields = new List<FieldNode>();
                    FlattenFields(layerProperty.Value, fields);
                    var protocol = MapProtocol(layerProperty.Name);
                    var displayName = MapDisplayName(protocol, layerProperty.Name);
                    var summary = $"{displayName}（tshark 识别，{fields.Count} 项字段）";
                    parsed.Add(new TSharkLayer(layerProperty.Name, displayName, protocol, summary, fields));
                }

                if (parsed.Count == 0)
                {
                    error = "EK JSON 中没有可用的协议层";
                    return false;
                }

                // 实测 tshark 5.0 的 layers 对象属性顺序并非协议栈顺序（如 tcp、mqtt、ip、frame、eth），
                // 必须按 frame.frame_protocols（如 "eth:ethertype:ip:tcp:mqtt"）重排，否则投影时会跳过错误的前缀层。
                var protocolOrder = ReadProtocolOrder(layersElement);
                layers = protocolOrder.Count == 0
                    ? parsed
                    : parsed.OrderBy(layer => RankOf(layer.FilterName, protocolOrder)).ToList();
                return true;
            }
        }

        error = "输出中没有含 layers 的 EK JSON 数据行";
        return false;
    }

    /// <summary>读取 <c>frame.frame_protocols</c> 的协议链（已归一为层 FilterName 风格），缺省返回空列表。</summary>
    private static List<string> ReadProtocolOrder(JsonElement layersElement)
    {
        var order = new List<string>();
        if (!layersElement.TryGetProperty("frame", out var frame) ||
            frame.ValueKind != JsonValueKind.Object ||
            !frame.TryGetProperty("frame_frame_protocols", out var protocols) ||
            protocols.ValueKind != JsonValueKind.String)
        {
            return order;
        }

        var text = protocols.GetString();
        if (string.IsNullOrEmpty(text))
        {
            return order;
        }

        foreach (var token in text.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            order.Add(NormalizeToken(token));
        }

        return order;
    }

    private static int RankOf(string filterName, List<string> protocolOrder)
    {
        var index = protocolOrder.IndexOf(NormalizeToken(filterName));
        // 不在协议链中的层（或重复出现的层）排在末尾，OrderBy 稳定排序保持其原有相对顺序。
        return index >= 0 ? index : int.MaxValue;
    }

    private static string NormalizeToken(string name)
    {
        var lower = name.ToLowerInvariant();
        // Wireshark 早期把 TLS 层记作 ssl，与 EK 层名 tls 统一。
        return lower == "ssl" ? "tls" : lower;
    }

    private static void FlattenFields(JsonElement element, List<FieldNode> fields)
    {
        foreach (var property in element.EnumerateObject())
        {
            var value = property.Value;
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    // 嵌套对象（如 *_tree 标志树）继续展开，字段名保持 EK 叶子键名。
                    FlattenFields(value, fields);
                    break;
                case JsonValueKind.Array:
                    AddArrayField(property.Name, value, fields);
                    break;
                case JsonValueKind.String:
                    AddField(property.Name, value.GetString() ?? string.Empty, fields);
                    break;
                case JsonValueKind.Number:
                case JsonValueKind.True:
                case JsonValueKind.False:
                    AddField(property.Name, value.GetRawText(), fields);
                    break;
                default:
                    // null/未定义值不产出字段（保持字段列表干净）。
                    break;
            }
        }
    }

    private static void AddArrayField(string filterName, JsonElement array, List<FieldNode> fields)
    {
        // EK 对标量字段常以单元素/多元素数组输出：合并为一行文本，多个对象元素则逐个递归展开。
        var scalarParts = new List<string>();
        var sawObject = false;
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object)
            {
                sawObject = true;
                FlattenFields(item, fields);
                continue;
            }

            var text = item.ValueKind switch
            {
                JsonValueKind.String => item.GetString() ?? string.Empty,
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => item.GetRawText(),
                _ => null,
            };
            if (text is not null)
            {
                scalarParts.Add(text);
            }
        }

        if (!sawObject && scalarParts.Count > 0)
        {
            AddField(filterName, string.Join(", ", scalarParts), fields);
        }
    }

    private static void AddField(string filterName, string displayValue, List<FieldNode> fields)
    {
        // tshark 不提供帧内字节偏移：统一记为 0 偏移/0 长度，字段值保留文本，显示过滤器按键名直接匹配。
        fields.Add(new FieldNode(
            filterName,
            filterName,
            Offset: 0,
            Length: 0,
            FieldType.String,
            Value: displayValue,
            DisplayValue: displayValue,
            FilterLiteral: displayValue));
    }

    private static ProtocolId MapProtocol(string filterName) => filterName.ToLowerInvariant() switch
    {
        "eth" => ProtocolId.Ethernet,
        "vlan" => ProtocolId.Vlan,
        "ip" => ProtocolId.Ipv4,
        "ipv6" => ProtocolId.Ipv6,
        "arp" => ProtocolId.Arp,
        "icmp" => ProtocolId.Icmp,
        "icmpv6" => ProtocolId.Icmpv6,
        "tcp" => ProtocolId.Tcp,
        "udp" => ProtocolId.Udp,
        "sctp" => ProtocolId.Sctp,
        "tls" or "ssl" => ProtocolId.Tls,
        "dns" => ProtocolId.Dns,
        "http" => ProtocolId.Http1,
        "http2" => ProtocolId.Http2,
        "http3" => ProtocolId.Http3,
        "quic" => ProtocolId.Quic,
        "websocket" => ProtocolId.WebSocket,
        "redis" => ProtocolId.Redis,
        "smtp" => ProtocolId.Smtp,
        "ftp" => ProtocolId.Ftp,
        "stun" => ProtocolId.Stun,
        "rtp" => ProtocolId.Rtp,
        "rtcp" => ProtocolId.Rtcp,
        "protobuf" => ProtocolId.Protobuf,
        "grpc" => ProtocolId.Grpc,
        // tshark 能识别但 NetLens 尚未内置枚举的协议：统一标为 Custom（FilterName 保留原协议名）。
        _ => ProtocolId.Custom,
    };

    private static string MapDisplayName(ProtocolId protocol, string filterName) => protocol switch
    {
        ProtocolId.Ethernet => "Ethernet II",
        ProtocolId.Vlan => "802.1Q VLAN",
        ProtocolId.Ipv4 => "Internet Protocol Version 4",
        ProtocolId.Ipv6 => "Internet Protocol Version 6",
        ProtocolId.Arp => "Address Resolution Protocol",
        ProtocolId.Icmp => "Internet Control Message Protocol",
        ProtocolId.Icmpv6 => "ICMPv6",
        ProtocolId.Tcp => "Transmission Control Protocol",
        ProtocolId.Udp => "User Datagram Protocol",
        ProtocolId.Sctp => "Stream Control Transmission Protocol",
        ProtocolId.Tls => "Transport Layer Security",
        ProtocolId.Dns => "Domain Name System",
        ProtocolId.Http1 => "Hypertext Transfer Protocol",
        ProtocolId.Http2 => "HTTP/2",
        ProtocolId.Http3 => "HTTP/3",
        ProtocolId.Quic => "QUIC",
        ProtocolId.WebSocket => "WebSocket",
        ProtocolId.Redis => "Redis",
        ProtocolId.Smtp => "SMTP",
        ProtocolId.Ftp => "FTP",
        ProtocolId.Stun => "STUN",
        ProtocolId.Rtp => "RTP",
        ProtocolId.Rtcp => "RTCP",
        ProtocolId.Protobuf => "Protocol Buffers",
        ProtocolId.Grpc => "gRPC",
        _ => filterName,
    };
}
