namespace NetLens.Modules.Dissection;

using System.Buffers.Binary;
using System.Net;
using NetLens.Kernel.Models;

/// <summary>传输层解析器共用辅助：从父 IP 节点取地址、端口/魔数启发式等。</summary>
internal static class TransportFormat
{
    /// <summary>HTTP/2 明文连接前言（24 字节）。</summary>
    public const int Http2PrefaceLength = 24;

    /// <summary>从父节点字段取源/目的 IP 地址；失败返回 <c>false</c>。</summary>
    public static bool TryGetAddresses(ProtocolNode? parent, out IPAddress src, out IPAddress dst)
    {
        src = IPAddress.None;
        dst = IPAddress.None;
        if (parent is null)
        {
            return false;
        }

        var srcText = parent.Field("ip.src")?.DisplayValue ?? parent.Field("ipv6.src")?.DisplayValue;
        var dstText = parent.Field("ip.dst")?.DisplayValue ?? parent.Field("ipv6.dst")?.DisplayValue;
        return IPAddress.TryParse(srcText, out src!) && IPAddress.TryParse(dstText, out dst!);
    }

    /// <summary>端口是否常见 HTTP 端口。</summary>
    public static bool IsHttpPort(int port) => port is 80 or 8000 or 8080 or 3128 or 8888;

    /// <summary>端口是否 DNS。</summary>
    public static bool IsDnsPort(int port) => port == 53;

    /// <summary>端口是否常见 TLS 端口。</summary>
    public static bool IsTlsPort(int port) => port is 443 or 8443 or 9443;

    /// <summary>端口是否常见 QUIC（HTTP/3）端口。</summary>
    public static bool IsQuicPort(int port) => port is 443 or 4433 or 8443;

    /// <summary>载荷是否是一串完整落在本包内的 WebSocket 帧（服务端未掩码 / 客户端掩码都支持）。</summary>
    public static bool LooksLikeWebSocketFrame(ReadOnlySpan<byte> payload)
    {
        var pos = 0;
        var frames = 0;
        while (pos < payload.Length && frames < 4)
        {
            if (!TryReadWebSocketFrameLength(payload[pos..], out var headerLength, out var payloadLength) ||
                headerLength + payloadLength > payload.Length - pos)
            {
                return false;
            }

            pos += headerLength + payloadLength;
            frames++;
        }

        return frames > 0 && pos == payload.Length;
    }

    /// <summary>校验 WebSocket 帧头并返回头长（含掩码键）与载荷长；不校验载荷是否已到齐。</summary>
    public static bool TryReadWebSocketFrameLength(ReadOnlySpan<byte> frame, out int headerLength, out int payloadLength)
    {
        headerLength = 0;
        payloadLength = 0;
        if (frame.Length < 2)
        {
            return false;
        }

        if ((frame[0] & 0x70) != 0)
        {
            return false; // RSV1-3 必须为 0（扩展协商在会话层处理）
        }

        var opcode = frame[0] & 0x0F;
        if (opcode is not (0 or 1 or 2 or 8 or 9 or 10))
        {
            return false;
        }

        var masked = (frame[1] & 0x80) != 0;
        var length7 = frame[1] & 0x7F;
        var header = 2;
        long length = length7;
        if (length7 == 126)
        {
            if (frame.Length < 4)
            {
                return false;
            }

            length = (frame[2] << 8) | frame[3];
            if (length < 126)
            {
                return false;
            }

            header = 4;
        }
        else if (length7 == 127)
        {
            if (frame.Length < 10)
            {
                return false;
            }

            // 超过 4 GB 的帧直接拒绝（int 偏移表示不了），高 32 位必须为 0。
            if (BinaryPrimitives.ReadUInt32BigEndian(frame.Slice(2, 4)) != 0)
            {
                return false;
            }

            length = BinaryPrimitives.ReadUInt32BigEndian(frame.Slice(6, 4));
            if (length < 65536)
            {
                return false;
            }

            header = 10;
        }

        if (masked)
        {
            header += 4;
        }

        if (frame.Length < header || length > int.MaxValue)
        {
            return false;
        }

        if (opcode >= 8 && length > 125)
        {
            return false; // 控制帧载荷上限 125 字节
        }

        headerLength = header;
        payloadLength = (int)length;
        return true;
    }

    /// <summary>载荷是否以 HTTP/2 明文连接前言开头。</summary>
    public static bool StartsWithHttp2Preface(ReadOnlySpan<byte> payload) =>
        payload.Length >= Http2PrefaceLength && payload[..Http2PrefaceLength].SequenceEqual("PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8);

    /// <summary>载荷是否像一个 HTTP/2 帧头（无前言的中途流也用这个判断）。</summary>
    public static bool LooksLikeHttp2Frame(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 9)
        {
            return false;
        }

        var length = (payload[0] << 16) | (payload[1] << 8) | payload[2];
        return length <= 16384 * 16 && payload[3] <= 9 && (payload[5] & 0x80) == 0;
    }

    /// <summary>TLS 记录层魔数启发：内容类型 20–23、主版本 3、次版本 ≤ 4、记录长度合理。</summary>
    public static bool LooksLikeTls(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 5)
        {
            return false;
        }

        var contentType = payload[0];
        if (contentType is not (20 or 21 or 22 or 23))
        {
            return false;
        }

        if (payload[1] != 3 || payload[2] > 4)
        {
            return false;
        }

        var recordLength = (payload[3] << 8) | payload[4];
        return recordLength is > 0 and <= 18432;
    }

    /// <summary>QUIC 版本是否 v1 / v2 / 草案版本。</summary>
    public static bool IsKnownQuicVersion(uint version) =>
        version is 0x00000001 or 0x6b3343cf || (version & 0xFFFFFF00) == 0xFF000000;

    /// <summary>QUIC 版本显示名。</summary>
    public static string QuicVersionName(uint version) => version switch
    {
        0x00000001 => "QUIC v1",
        0x6b3343cf => "QUIC v2",
        0 => "Version Negotiation",
        _ when (version & 0xFFFFFF00) == 0xFF000000 => $"QUIC draft-{version & 0xFF}",
        _ => $"Unknown (0x{version:x8})",
    };

    /// <summary>QUIC 头部启发：固定位为 1；长头部要求已知版本/版本协商，短头部仅在常见 QUIC 端口接受。</summary>
    public static bool LooksLikeQuic(ReadOnlySpan<byte> payload, int srcPort, int dstPort)
    {
        if (payload.Length < 7)
        {
            return false;
        }

        var first = payload[0];
        if ((first & 0x40) == 0)
        {
            return false;
        }

        if ((first & 0x80) != 0)
        {
            var version = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(1, 4));
            return version == 0 || IsKnownQuicVersion(version);
        }

        return IsQuicPort(srcPort) || IsQuicPort(dstPort);
    }

    /// <summary>TCP 标志位文本。</summary>
    public static string FlagsText(byte flags)
    {
        var parts = new List<string>(4);
        if ((flags & 0x02) != 0)
        {
            parts.Add("SYN");
        }

        if ((flags & 0x10) != 0)
        {
            parts.Add("ACK");
        }

        if ((flags & 0x08) != 0)
        {
            parts.Add("PSH");
        }

        if ((flags & 0x01) != 0)
        {
            parts.Add("FIN");
        }

        if ((flags & 0x04) != 0)
        {
            parts.Add("RST");
        }

        if ((flags & 0x20) != 0)
        {
            parts.Add("URG");
        }

        return string.Join(", ", parts);
    }
}
