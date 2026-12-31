namespace NetLens.Modules.Filtering;

using System.Globalization;
using System.Net;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>内置过滤字段注册：包级计算字段、协议存在性字段与常用解析字段（通用树查找）。</summary>
public static class BuiltInFilterFields
{
    private static readonly (string Name, FieldType Type)[] DissectorFields =
    [
        ("ip.src", FieldType.IPv4),
        ("ip.dst", FieldType.IPv4),
        ("ip.ttl", FieldType.UInt8),
        ("ip.proto", FieldType.UInt8),
        ("ip.len", FieldType.UInt16),
        ("ipv6.src", FieldType.IPv6),
        ("ipv6.dst", FieldType.IPv6),
        ("ipv6.hlim", FieldType.UInt8),
        ("tcp.srcport", FieldType.UInt16),
        ("tcp.dstport", FieldType.UInt16),
        ("tcp.flags", FieldType.UInt8),
        ("tcp.len", FieldType.UInt16),
        ("tcp.window_size", FieldType.UInt16),
        ("udp.srcport", FieldType.UInt16),
        ("udp.dstport", FieldType.UInt16),
        ("udp.length", FieldType.UInt16),
        ("http.request.method", FieldType.String),
        ("http.request.uri", FieldType.String),
        ("http.host", FieldType.String),
        ("http.user_agent", FieldType.String),
        ("http.response.code", FieldType.UInt16),
        ("dns.qry.name", FieldType.String),
        ("dns.id", FieldType.UInt16),
        ("dns.flags.response", FieldType.Boolean),
        ("dns.qry.type", FieldType.UInt16),
        ("tls.record.content_type", FieldType.UInt8),
        ("tls.record.version", FieldType.UInt16),
        ("tls.handshake.type", FieldType.UInt8),
        ("tls.handshake.extensions_server_name", FieldType.String),
        ("tls.handshake.extensions_alpn_str", FieldType.String),
        ("http2.type", FieldType.UInt8),
        ("http2.streamid", FieldType.UInt32),
        ("http2.header.name", FieldType.String),
        ("http2.header.value", FieldType.String),
        ("quic.version", FieldType.UInt32),
        ("quic.long_packet_type", FieldType.UInt8),
    ];

    private static readonly string[] ProtocolFields = ["eth", "ip", "ipv6", "tcp", "udp", "http", "http2", "http3", "tls", "quic", "dns", "arp", "icmp", "icmpv6", "websocket"];

    /// <summary>向注册表登记全部内置字段。</summary>
    public static void RegisterAll(FilterFieldRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        RegisterPacketFields(registry);
        RegisterAppFields(registry);
        RegisterFlowFields(registry);
        RegisterDissectorFields(registry);
        RegisterProtocolFields(registry);
    }

    private static void RegisterPacketFields(FilterFieldRegistry registry)
    {
        registry.Register(
            new FilterField("pkt.len", FieldType.UInt32, IsGenerated: true),
            static (FilterEvalContext ctx, out FieldValueList values) =>
            {
                values = FieldValueList.Single(FieldValue.FromNumber(ctx.Packet.CapturedLength));
                return true;
            });
        registry.Register(
            new FilterField("pkt.orig_len", FieldType.UInt32, IsGenerated: true),
            static (FilterEvalContext ctx, out FieldValueList values) =>
            {
                values = FieldValueList.Single(FieldValue.FromNumber(ctx.Packet.OriginalLength));
                return true;
            });
        registry.Register(
            new FilterField("pkt.app", FieldType.String, IsGenerated: true),
            static (FilterEvalContext ctx, out FieldValueList values) =>
            {
                values = FieldValueList.Single(FieldValue.FromString(ProtocolNames.FilterName(ctx.Packet.AppProtocol)));
                return true;
            });
        registry.Register(
            new FilterField("pkt.top", FieldType.String, IsGenerated: true),
            static (FilterEvalContext ctx, out FieldValueList values) =>
            {
                values = FieldValueList.Single(FieldValue.FromString(ProtocolNames.FilterName(ctx.Packet.TopProtocol)));
                return true;
            });
        registry.Register(
            new FilterField("pkt.direction", FieldType.String, IsGenerated: true),
            static (FilterEvalContext ctx, out FieldValueList values) =>
            {
                values = FieldValueList.Single(FieldValue.FromString(ctx.Packet.Direction switch
                {
                    PacketDirection.Inbound => "inbound",
                    PacketDirection.Outbound => "outbound",
                    _ => "unknown",
                }));
                return true;
            });
        registry.Register(
            new FilterField("pkt.verdict", FieldType.String, IsGenerated: true),
            static (FilterEvalContext ctx, out FieldValueList values) =>
            {
                values = FieldValueList.Single(FieldValue.FromString(ctx.Packet.Verdict switch
                {
                    PacketVerdict.Pass => "pass",
                    PacketVerdict.Modified => "modified",
                    PacketVerdict.Blocked => "blocked",
                    PacketVerdict.Dropped => "dropped",
                    _ => "none",
                }));
                return true;
            });
        registry.Register(
            new FilterField("pkt.has_expert", FieldType.Boolean, IsGenerated: true),
            static (FilterEvalContext ctx, out FieldValueList values) =>
            {
                values = FieldValueList.Single(FieldValue.FromBoolean(ctx.Packet.Experts.Count > 0));
                return true;
            });
    }

    /// <summary>应用维度字段（F59 应用归属）：值来自包的应用归属（<see cref="PacketRecord.Ownership"/>），无归属时字段不产出值（条件不命中）。</summary>
    private static void RegisterAppFields(FilterFieldRegistry registry)
    {
        registry.Register(
            new FilterField("app.name", FieldType.String, IsGenerated: true),
            static (FilterEvalContext ctx, out FieldValueList values) =>
            {
                if (ctx.Packet.Ownership is not { } owner || string.IsNullOrEmpty(owner.ProcessName))
                {
                    values = default;
                    return false;
                }

                values = FieldValueList.Single(FieldValue.FromString(owner.ProcessName));
                return true;
            });
        registry.Register(
            new FilterField("app.id", FieldType.String, IsGenerated: true),
            static (FilterEvalContext ctx, out FieldValueList values) =>
            {
                if (ctx.Packet.Ownership is not { } owner || string.IsNullOrEmpty(owner.AppId))
                {
                    values = default;
                    return false;
                }

                values = FieldValueList.Single(FieldValue.FromString(owner.AppId));
                return true;
            });
        registry.Register(
            new FilterField("app.pid", FieldType.UInt32, IsGenerated: true),
            static (FilterEvalContext ctx, out FieldValueList values) =>
            {
                if (ctx.Packet.Ownership is not { } owner || owner.Pid <= 0)
                {
                    values = default;
                    return false;
                }

                values = FieldValueList.Single(FieldValue.FromNumber(owner.Pid));
                return true;
            });
        registry.Register(
            new FilterField("app.path", FieldType.String, IsGenerated: true),
            static (FilterEvalContext ctx, out FieldValueList values) =>
            {
                if (ctx.Packet.Ownership is not { } owner || string.IsNullOrEmpty(owner.Path))
                {
                    values = default;
                    return false;
                }

                values = FieldValueList.Single(FieldValue.FromString(owner.Path));
                return true;
            });
    }

    private static void RegisterFlowFields(FilterFieldRegistry registry)
    {
        registry.Register(
            new FilterField("tcp.port", FieldType.UInt16, "tcp", IsGenerated: true),
            static (FilterEvalContext ctx, out FieldValueList values) =>
            {
                if (ctx.Packet.FlowKey is { } key && key.Transport == ProtocolId.Tcp)
                {
                    values = FieldValueList.Pair(FieldValue.FromNumber(key.SrcPort), FieldValue.FromNumber(key.DstPort));
                    return true;
                }

                values = default;
                return false;
            });
        registry.Register(
            new FilterField("udp.port", FieldType.UInt16, "udp", IsGenerated: true),
            static (FilterEvalContext ctx, out FieldValueList values) =>
            {
                if (ctx.Packet.FlowKey is { } key && key.Transport == ProtocolId.Udp)
                {
                    values = FieldValueList.Pair(FieldValue.FromNumber(key.SrcPort), FieldValue.FromNumber(key.DstPort));
                    return true;
                }

                values = default;
                return false;
            });
        registry.Register(
            new FilterField("ip.addr", FieldType.IPv4, "ip", IsGenerated: true),
            static (FilterEvalContext ctx, out FieldValueList values) =>
            {
                if (ctx.Packet.FlowKey is { } key)
                {
                    values = FieldValueList.Pair(FieldValue.FromIp(key.Src.ToString()), FieldValue.FromIp(key.Dst.ToString()));
                    return true;
                }

                values = default;
                return false;
            });
    }

    private static void RegisterDissectorFields(FilterFieldRegistry registry)
    {
        foreach (var (name, type) in DissectorFields)
        {
            var fieldName = name;
            registry.Register(new FilterField(fieldName, type), (FilterEvalContext ctx, out FieldValueList values) => ResolveDissectorField(fieldName, ctx, out values));
        }
    }

    private static void RegisterProtocolFields(FilterFieldRegistry registry)
    {
        foreach (var protocol in ProtocolFields)
        {
            var protocolName = protocol;
            registry.Register(
                new FilterField(protocolName, FieldType.Boolean, IsGenerated: true),
                (FilterEvalContext ctx, out FieldValueList values) =>
                {
                    values = FieldValueList.Single(FieldValue.FromBoolean(HasProtocol(protocolName, ctx)));
                    return true;
                });
        }
    }

    private static bool ResolveDissectorField(string name, FilterEvalContext ctx, out FieldValueList values)
    {
        if (ctx.Dissection is not null)
        {
            foreach (var node in ctx.Dissection.Walk())
            {
                var field = node.Field(name);
                if (field is not null)
                {
                    values = FieldValueList.Single(ToFieldValue(field));
                    return true;
                }
            }
        }

        values = default;
        return false;
    }

    private static bool HasProtocol(string name, FilterEvalContext ctx)
    {
        if (ctx.Dissection is not null)
        {
            foreach (var node in ctx.Dissection.Walk())
            {
                if (string.Equals(node.FilterName, name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return string.Equals(ProtocolNames.FilterName(ctx.Packet.AppProtocol), name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(ProtocolNames.FilterName(ctx.Packet.TopProtocol), name, StringComparison.OrdinalIgnoreCase);
    }

    private static FieldValue ToFieldValue(FieldNode field)
    {
        switch (field.Type)
        {
            case FieldType.Boolean:
                return FieldValue.FromBoolean(field.Value is bool flag && flag);
            case FieldType.IPv4:
            case FieldType.IPv6:
                return FieldValue.FromIp(field.DisplayValue);
            case FieldType.UInt8:
            case FieldType.UInt16:
            case FieldType.UInt32:
            case FieldType.UInt64:
            case FieldType.Int32:
            case FieldType.Int64:
            case FieldType.Float:
            case FieldType.Double:
                if (field.Value is IConvertible convertible && field.Value is not string)
                {
                    try
                    {
                        return FieldValue.FromNumber(convertible.ToDouble(CultureInfo.InvariantCulture));
                    }
                    catch (FormatException)
                    {
                        // 回退按文本解析。
                    }
                }

                return double.TryParse(field.DisplayValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                    ? FieldValue.FromNumber(parsed)
                    : FieldValue.FromString(field.DisplayValue);
            default:
                return FieldValue.FromString(field.DisplayValue);
        }
    }
}

/// <summary>协议枚举 → 显示过滤器名称映射（与解析器 FilterName 一致）。</summary>
internal static class ProtocolNames
{
    public static string FilterName(ProtocolId id) => id switch
    {
        ProtocolId.Ethernet => "eth",
        ProtocolId.Vlan => "vlan",
        ProtocolId.LinuxSll => "sll",
        ProtocolId.NullLoopback => "null",
        ProtocolId.Ipv4 => "ip",
        ProtocolId.Ipv6 => "ipv6",
        ProtocolId.Arp => "arp",
        ProtocolId.Icmp => "icmp",
        ProtocolId.Icmpv6 => "icmpv6",
        ProtocolId.Tcp => "tcp",
        ProtocolId.Udp => "udp",
        ProtocolId.Dns => "dns",
        ProtocolId.Http1 => "http",
        ProtocolId.Http2 => "http2",
        ProtocolId.Http3 => "http3",
        ProtocolId.Tls => "tls",
        ProtocolId.Quic => "quic",
        ProtocolId.Unknown => "unknown",
        _ => id.ToString().ToLowerInvariant(),
    };
}
