namespace NetLens.Dissection.Tests;

using System.Buffers.Binary;
using System.Text;

/// <summary>构造测试用以太网帧（Ethernet + IPv4 + TCP/UDP + 应用负载）。</summary>
internal static class FrameFixture
{
    public static byte[] HttpGetFrame()
    {
        var http = Encoding.ASCII.GetBytes("GET /index.html HTTP/1.1\r\nHost: example.com\r\n\r\n");
        return Ethernet(0x0800, Ipv4(6, [10, 0, 0, 1], [10, 0, 0, 2], Tcp(12345, 80, http)));
    }

    public static byte[] DnsQueryFrame()
    {
        byte[] dns =
        [
            0x12, 0x34, 0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x07, (byte)'e', (byte)'x', (byte)'a', (byte)'m', (byte)'p', (byte)'l', (byte)'e',
            0x03, (byte)'c', (byte)'o', (byte)'m', 0x00,
            0x00, 0x01, 0x00, 0x01,
        ];
        return Ethernet(0x0800, Ipv4(17, [10, 0, 0, 1], [8, 8, 8, 8], Udp(53000, 53, dns)));
    }

    public static byte[] UnknownEtherTypeFrame() => Ethernet(0x88B5, [1, 2, 3, 4]);

    /// <summary>TLS 1.2 记录层 ClientHello：SNI=example.com，ALPN=h2,http/1.1，supported_versions=TLS 1.3/TLS 1.2。</summary>
    public static byte[] TlsClientHelloFrame()
    {
        var body = new List<byte> { 0x03, 0x03 };
        for (var i = 0; i < 32; i++)
        {
            body.Add((byte)i);
        }

        body.Add(0x00); // session id 长度
        body.AddRange([0x00, 0x04, 0x13, 0x01, 0xC0, 0x2F]); // 两个密码套件
        body.AddRange([0x01, 0x00]); // 压缩方法

        var extensions = new List<byte>();
        AddExtension(extensions, 0x0000, [0x00, 0x0E, 0x00, 0x00, 0x0B, .. "example.com"u8.ToArray()]);
        AddExtension(extensions, 0x0010, [0x00, 0x0C, 0x02, (byte)'h', (byte)'2', 0x08, .. "http/1.1"u8.ToArray()]);
        AddExtension(extensions, 0x002B, [0x04, 0x03, 0x04, 0x03, 0x03]);
        body.Add((byte)(extensions.Count >> 8));
        body.Add((byte)extensions.Count);
        body.AddRange(extensions);

        var handshake = new List<byte> { 0x01, (byte)(body.Count >> 16), (byte)(body.Count >> 8), (byte)body.Count };
        handshake.AddRange(body);

        var record = new byte[5 + handshake.Count];
        record[0] = 0x16;
        record[1] = 0x03;
        record[2] = 0x01;
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(3), (ushort)handshake.Count);
        handshake.CopyTo(record, 5);
        return Ethernet(0x0800, Ipv4(6, [10, 0, 0, 1], [93, 184, 216, 34], Tcp(54321, 443, record)));
    }

    /// <summary>TLS Application Data 记录（6 字节载荷）。</summary>
    public static byte[] TlsApplicationDataFrame()
    {
        byte[] record = [0x17, 0x03, 0x03, 0x00, 0x06, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06];
        return Ethernet(0x0800, Ipv4(6, [10, 0, 0, 1], [93, 184, 216, 34], Tcp(54321, 443, record)));
    }

    /// <summary>声明长度 256 字节但只带 10 字节载荷的截断 TLS 记录。</summary>
    public static byte[] TlsTruncatedRecordFrame()
    {
        byte[] record = [0x17, 0x03, 0x03, 0x01, 0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A];
        return Ethernet(0x0800, Ipv4(6, [10, 0, 0, 1], [93, 184, 216, 34], Tcp(54321, 443, record)));
    }

    /// <summary>明文 h2c：连接前言 + SETTINGS（MAX_CONCURRENT_STREAMS=100）+ HEADERS（:method GET、:path /、:authority example.com）。</summary>
    public static byte[] Http2PrefaceFrame()
    {
        var payload = new List<byte>();
        payload.AddRange("PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8.ToArray());
        payload.AddRange([0x00, 0x00, 0x06, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00]);
        payload.AddRange([0x00, 0x03, 0x00, 0x00, 0x00, 0x64]);
        payload.AddRange([0x00, 0x00, 0x0F, 0x01, 0x05, 0x00, 0x00, 0x00, 0x01]);
        payload.AddRange([0x82, 0x84, 0x01, 0x0B, .. "example.com"u8.ToArray()]);
        return Ethernet(0x0800, Ipv4(6, [10, 0, 0, 1], [10, 0, 0, 2], Tcp(54321, 8080, payload.ToArray())));
    }

    /// <summary>MITM 中途抓到的 h2 帧序列（无连接前言）：SETTINGS + HEADERS（:method GET、:path /、:authority example.com）。</summary>
    public static byte[] Http2FramesWithoutPreface()
    {
        var payload = new List<byte>();
        payload.AddRange([0x00, 0x00, 0x06, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00]);
        payload.AddRange([0x00, 0x03, 0x00, 0x00, 0x00, 0x64]);
        payload.AddRange([0x00, 0x00, 0x0F, 0x01, 0x05, 0x00, 0x00, 0x00, 0x01]);
        payload.AddRange([0x82, 0x84, 0x01, 0x0B, .. "example.com"u8.ToArray()]);
        return Ethernet(0x0800, Ipv4(6, [10, 0, 0, 1], [10, 0, 0, 2], Tcp(54321, 443, payload.ToArray())));
    }

    /// <summary>STUN Binding Success Response（3478 → 54321）：XOR-MAPPED-ADDRESS 192.0.2.1:32853。</summary>
    public static byte[] StunBindingResponseFrame()
    {
        var payload = new List<byte>
        {
            0x01, 0x01, 0x00, 0x0C,
            0x21, 0x12, 0xA4, 0x42,
            0xB7, 0xE7, 0xA7, 0x01, 0xBC, 0x34, 0xD6, 0x86, 0xFA, 0x87, 0xDF, 0xAE,
            0x00, 0x20, 0x00, 0x08,
            0x00, 0x01, 0xA1, 0x47, 0xE1, 0x12, 0xA6, 0x43,
        };
        return Ethernet(0x0800, Ipv4(17, [10, 0, 0, 2], [10, 0, 0, 1], Udp(3478, 54321, payload.ToArray())));
    }

    /// <summary>TURN Allocate Success Response（0x0103）：LIFETIME=600s + SOFTWARE="coturn"。</summary>
    public static byte[] TurnAllocateSuccessFrame()
    {
        byte[] payload =
        [
            0x01, 0x03, 0x00, 0x14,
            0x21, 0x12, 0xA4, 0x42,
            0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C,
            0x00, 0x0D, 0x00, 0x04, 0x00, 0x00, 0x02, 0x58,
            0x80, 0x22, 0x00, 0x06, .. "coturn"u8.ToArray(), 0x00, 0x00,
        ];
        return Ethernet(0x0800, Ipv4(17, [10, 0, 0, 2], [10, 0, 0, 1], Udp(3478, 54321, payload)));
    }

    /// <summary>已升级连接的 WebSocket 明文：客户端掩码 Text "hello" + 服务端 Close 1000 "bye"（443 端口，模拟 MITM 明文）。</summary>
    public static byte[] WebSocketFrames()
    {
        byte[] mask = [0x37, 0xFA, 0x21, 0x3D];
        var text = "hello"u8.ToArray();
        var payload = new List<byte> { 0x81, 0x80 | 5 };
        payload.AddRange(mask);
        for (var i = 0; i < text.Length; i++)
        {
            payload.Add((byte)(text[i] ^ mask[i % 4]));
        }

        payload.AddRange([0x88, 5, 0x03, 0xE8, .. "bye"u8.ToArray()]);
        return Ethernet(0x0800, Ipv4(6, [10, 0, 0, 1], [10, 0, 0, 2], Tcp(54321, 443, payload.ToArray())));
    }

    /// <summary>QUIC v1 Initial 长头部：DCID=0102030405060708，SCID=AABBCCDD，载荷长度 20。</summary>
    public static byte[] QuicInitialFrame()
    {
        var payload = new List<byte>
        {
            0xC3, 0x00, 0x00, 0x00, 0x01,
            0x08, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08,
            0x04, 0xAA, 0xBB, 0xCC, 0xDD,
            0x00, 0x14,
        };
        for (var i = 0; i < 20; i++)
        {
            payload.Add((byte)i);
        }

        return Ethernet(0x0800, Ipv4(17, [10, 0, 0, 1], [10, 0, 0, 2], Udp(54321, 443, payload.ToArray())));
    }

    /// <summary>QUIC 短头部包（常见 QUIC 端口 443）：固定位 1、包号长度 3。</summary>
    public static byte[] QuicShortHeaderFrame()
    {
        byte[] payload = [0x43, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F];
        return Ethernet(0x0800, Ipv4(17, [10, 0, 0, 1], [10, 0, 0, 2], Udp(54321, 443, payload)));
    }

    /// <summary>截断的 QUIC v1 长头部：声明 DCID 8 字节但只有 2 字节。</summary>
    public static byte[] QuicTruncatedFrame()
    {
        byte[] payload = [0xC3, 0x00, 0x00, 0x00, 0x01, 0x08, 0x01, 0x02];
        return Ethernet(0x0800, Ipv4(17, [10, 0, 0, 1], [10, 0, 0, 2], Udp(54321, 443, payload)));
    }

    /// <summary>WebSocket 握手请求（HTTP Upgrade）。</summary>
    public static byte[] HttpWebSocketHandshakeFrame()
    {
        var http = Encoding.ASCII.GetBytes(
            "GET /chat HTTP/1.1\r\nHost: example.com\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
            + "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n\r\n");
        return Ethernet(0x0800, Ipv4(6, [10, 0, 0, 1], [10, 0, 0, 2], Tcp(12345, 80, http)));
    }

    /// <summary>SSE 响应（Content-Type: text/event-stream）。</summary>
    public static byte[] HttpSseResponseFrame()
    {
        var http = Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-cache\r\n\r\ndata: tick\n\n");
        return Ethernet(0x0800, Ipv4(6, [10, 0, 0, 2], [10, 0, 0, 1], Tcp(80, 12345, http)));
    }

    private static void AddExtension(List<byte> extensions, ushort type, byte[] data)
    {
        extensions.Add((byte)(type >> 8));
        extensions.Add((byte)type);
        extensions.Add((byte)(data.Length >> 8));
        extensions.Add((byte)data.Length);
        extensions.AddRange(data);
    }

    private static byte[] Ethernet(ushort etherType, byte[] payload)
    {
        var frame = new byte[14 + payload.Length];
        byte[] dst = [0x02, 0x00, 0x00, 0x00, 0x00, 0x02];
        byte[] src = [0x02, 0x00, 0x00, 0x00, 0x00, 0x01];
        dst.CopyTo(frame, 0);
        src.CopyTo(frame, 6);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12), etherType);
        payload.CopyTo(frame, 14);
        return frame;
    }

    private static byte[] Ipv4(byte protocol, byte[] src, byte[] dst, byte[] payload)
    {
        var packet = new byte[20 + payload.Length];
        packet[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), (ushort)packet.Length);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4), 0x1234);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6), 0x4000);
        packet[8] = 64;
        packet[9] = protocol;
        src.CopyTo(packet, 12);
        dst.CopyTo(packet, 16);
        payload.CopyTo(packet, 20);
        return packet;
    }

    private static byte[] Tcp(ushort srcPort, ushort dstPort, byte[] payload)
    {
        var segment = new byte[20 + payload.Length];
        BinaryPrimitives.WriteUInt16BigEndian(segment, srcPort);
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), dstPort);
        BinaryPrimitives.WriteUInt32BigEndian(segment.AsSpan(4), 1000);
        segment[12] = 0x50;
        segment[13] = 0x18;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(14), 65535);
        payload.CopyTo(segment, 20);
        return segment;
    }

    private static byte[] Udp(ushort srcPort, ushort dstPort, byte[] payload)
    {
        var datagram = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt16BigEndian(datagram, srcPort);
        BinaryPrimitives.WriteUInt16BigEndian(datagram.AsSpan(2), dstPort);
        BinaryPrimitives.WriteUInt16BigEndian(datagram.AsSpan(4), (ushort)datagram.Length);
        payload.CopyTo(datagram, 8);
        return datagram;
    }
}
