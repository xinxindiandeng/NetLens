namespace NetLens.Modules.Rules;

using System.Buffers.Binary;
using NetLens.Kernel.Models;

/// <summary>
/// 修复器共用的最小帧布局解析（以太网/802.1Q → IPv4/IPv6 → TCP/UDP → 应用载荷偏移），
/// 以及校验和、顶层协议推断辅助。仅覆盖修复链需要的字段，不替代完整解析器。
/// </summary>
internal readonly struct FrameLayout
{
    private static readonly byte[] Http2Preface = "PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8.ToArray();

    private FrameLayout(
        int ipOffset,
        byte ipVersion,
        int ipHeaderLength,
        int transportOffset,
        byte transportProtocol,
        int payloadOffset,
        bool isIpFragment,
        bool isIpv6Fragment)
    {
        IpOffset = ipOffset;
        IpVersion = ipVersion;
        IpHeaderLength = ipHeaderLength;
        TransportOffset = transportOffset;
        TransportProtocol = transportProtocol;
        PayloadOffset = payloadOffset;
        IsIpFragment = isIpFragment;
        IsIpv6Fragment = isIpv6Fragment;
    }

    /// <summary>L3 起始偏移（以太网头之后）。</summary>
    public int IpOffset { get; }

    /// <summary>IP 版本（4 或 6）。</summary>
    public byte IpVersion { get; }

    /// <summary>IP 首部长度（IPv4 为 IHL，IPv6 为 40 + 已识别扩展头）。</summary>
    public int IpHeaderLength { get; }

    /// <summary>L4 起始偏移（无 L4 解析时为 -1）。</summary>
    public int TransportOffset { get; }

    /// <summary>L4 协议号（TCP=6、UDP=17）。</summary>
    public byte TransportProtocol { get; }

    /// <summary>应用载荷起始偏移（无 L4 时为 L3 载荷起点）。</summary>
    public int PayloadOffset { get; }

    /// <summary>是否已解析出 L4。</summary>
    public bool HasTransport => TransportOffset >= 0;

    /// <summary>IPv4 分片包（MF≠0 或 fragOffset≠0）。</summary>
    public bool IsIpFragment { get; }

    /// <summary>IPv6 含分片扩展头（Next Header=44）。</summary>
    public bool IsIpv6Fragment { get; }

    /// <summary>是否为 TCP。</summary>
    public bool IsTcp => HasTransport && TransportProtocol == 6;

    /// <summary>是否为 UDP。</summary>
    public bool IsUdp => HasTransport && TransportProtocol == 17;

    /// <summary>取载荷切片。</summary>
    public ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> frame) =>
        PayloadOffset >= 0 && PayloadOffset <= frame.Length ? frame[PayloadOffset..] : default;

    /// <summary>解析帧布局；无法识别链路/IP/传输头时返回 <see langword="false"/>。</summary>
    public static bool TryParse(ReadOnlySpan<byte> frame, out FrameLayout layout)
    {
        layout = default;
        if (frame.Length < 20)
        {
            return false;
        }

        byte version;
        var ipOffset = 0;
        var ether = frame.Length >= 14 ? BinaryPrimitives.ReadUInt16BigEndian(frame[12..]) : (ushort)0;
        if (ether is 0x0800 or 0x86DD)
        {
            version = (byte)(ether == 0x0800 ? 4 : 6);
            ipOffset = 14;
        }
        else if (ether is 0x8100 or 0x88A8 && TryParseVlan(frame, out version, out ipOffset))
        {
            // 已由 TryParseVlan 给出 IP 版本与偏移。
        }
        else
        {
            var first = frame[0] >> 4;
            if (first is not (4 or 6))
            {
                return false;
            }

            version = (byte)first;
            ipOffset = 0;
        }

        if (version == 4)
        {
            return TryParseIpv4(frame, ipOffset, out layout);
        }

        if (version == 6)
        {
            return TryParseIpv6(frame, ipOffset, out layout);
        }

        return false;
    }

    /// <summary>推断顶层协议（TLS 记录 / HTTP/2 明文前言 / HTTP/1.x / L4 / L3）。</summary>
    public static ProtocolId DetectTopProtocol(ReadOnlySpan<byte> frame)
    {
        if (!TryParse(frame, out var layout))
        {
            return ProtocolId.Unknown;
        }

        var payload = layout.Payload(frame);
        if (IsTlsRecord(payload))
        {
            return ProtocolId.Tls;
        }

        if (payload.Length >= Http2Preface.Length && payload[..Http2Preface.Length].SequenceEqual(Http2Preface))
        {
            return ProtocolId.Http2;
        }

        if (IsHttp1(payload))
        {
            return ProtocolId.Http1;
        }

        if (layout.IsTcp)
        {
            return ProtocolId.Tcp;
        }

        if (layout.IsUdp)
        {
            return ProtocolId.Udp;
        }

        return layout.IpVersion == 4 ? ProtocolId.Ipv4 : ProtocolId.Ipv6;
    }

    /// <summary>载荷是否像 TLS 记录（内容类型 20..23 + 版本主号 3）。</summary>
    public static bool IsTlsRecord(ReadOnlySpan<byte> payload) =>
        payload.Length >= 5 && payload[0] is >= 20 and <= 23 && payload[1] == 3 && payload[2] <= 4;

    /// <summary>载荷是否像明文 HTTP/1.x（请求行方法或 <c>HTTP/1.</c> 响应行 + 头部结束符）。</summary>
    public static bool IsHttp1(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 16)
        {
            return false;
        }

        var looks = payload.StartsWith("HTTP/1."u8)
            || payload.StartsWith("GET "u8)
            || payload.StartsWith("POST "u8)
            || payload.StartsWith("PUT "u8)
            || payload.StartsWith("DELETE "u8)
            || payload.StartsWith("HEAD "u8)
            || payload.StartsWith("OPTIONS "u8)
            || payload.StartsWith("PATCH "u8)
            || payload.StartsWith("TRACE "u8)
            || payload.StartsWith("CONNECT "u8);
        return looks && payload.IndexOf("\r\n\r\n"u8) >= 0;
    }

    private static bool TryParseVlan(ReadOnlySpan<byte> frame, out byte version, out int ipOffset)
    {
        version = 0;
        ipOffset = 0;
        var pos = 14;
        for (var i = 0; i < 2 && pos + 4 <= frame.Length; i++)
        {
            var inner = BinaryPrimitives.ReadUInt16BigEndian(frame[(pos + 2)..]);
            pos += 4;
            if (inner is 0x8100 or 0x88A8)
            {
                continue;
            }

            if (inner is 0x0800 or 0x86DD)
            {
                version = (byte)(inner == 0x0800 ? 4 : 6);
                ipOffset = pos;
                return true;
            }

            return false;
        }

        return false;
    }

    private static bool TryParseIpv4(ReadOnlySpan<byte> frame, int ipOffset, out FrameLayout layout)
    {
        layout = default;
        if (frame.Length < ipOffset + 20 || (frame[ipOffset] >> 4) != 4)
        {
            return false;
        }

        var ihl = (frame[ipOffset] & 0x0F) * 4;
        if (ihl < 20 || frame.Length < ipOffset + ihl)
        {
            return false;
        }

        var fragmentField = BinaryPrimitives.ReadUInt16BigEndian(frame[(ipOffset + 6)..]);
        var fragment = (fragmentField & 0x2000) != 0 || (fragmentField & 0x1FFF) != 0;
        var protocol = frame[ipOffset + 9];
        return TryBuild(frame, ipOffset, 4, ihl, protocol, fragment, false, out layout);
    }

    private static bool TryParseIpv6(ReadOnlySpan<byte> frame, int ipOffset, out FrameLayout layout)
    {
        layout = default;
        if (frame.Length < ipOffset + 40 || (frame[ipOffset] >> 4) != 6)
        {
            return false;
        }

        var next = frame[ipOffset + 6];
        var pos = ipOffset + 40;
        var fragment = false;
        for (var i = 0; i < 4; i++)
        {
            if (next is not (0 or 43 or 44 or 60))
            {
                break;
            }

            if (frame.Length < pos + 2)
            {
                return false;
            }

            var extNext = frame[pos];
            var extLength = next == 44 ? 8 : (frame[pos + 1] + 1) * 8;
            if (frame.Length < pos + extLength)
            {
                return false;
            }

            if (next == 44)
            {
                fragment = true;
            }

            next = extNext;
            pos += extLength;
        }

        var headerLength = pos - ipOffset;
        return TryBuild(frame, ipOffset, 6, headerLength, next, false, fragment, out layout);
    }

    private static bool TryBuild(
        ReadOnlySpan<byte> frame,
        int ipOffset,
        byte ipVersion,
        int ipHeaderLength,
        byte protocol,
        bool ipv4Fragment,
        bool ipv6Fragment,
        out FrameLayout layout)
    {
        layout = default;
        var transport = ipOffset + ipHeaderLength;
        var payloadOffset = transport;
        if (protocol == 6)
        {
            if (frame.Length < transport + 20)
            {
                return false;
            }

            var dataOffset = (frame[transport + 12] >> 4) * 4;
            if (dataOffset < 20 || frame.Length < transport + dataOffset)
            {
                return false;
            }

            payloadOffset = transport + dataOffset;
        }
        else if (protocol == 17)
        {
            if (frame.Length < transport + 8)
            {
                return false;
            }

            payloadOffset = transport + 8;
        }

        layout = new FrameLayout(
            ipOffset,
            ipVersion,
            ipHeaderLength,
            transport,
            protocol,
            payloadOffset,
            ipv4Fragment,
            ipv6Fragment);
        return true;
    }
}
