namespace NetLens.Filtering.Tests;

using System.Buffers.Binary;
using System.Text;

/// <summary>构造测试用以太网帧（Ethernet + IPv4 + TCP/UDP + 应用负载）。</summary>
internal static class FrameFixture
{
    public static byte[] HttpGetFrame()
    {
        var http = Encoding.ASCII.GetBytes("GET /index.html HTTP/1.1\r\nHost: example.com\r\nUser-Agent: netlens-test\r\n\r\n");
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

    public static byte[] TlsClientHelloFrame()
    {
        var body = new List<byte> { 0x03, 0x03 };
        for (var i = 0; i < 32; i++)
        {
            body.Add((byte)i);
        }

        body.Add(0x00);
        body.AddRange([0x00, 0x04, 0x13, 0x01, 0xC0, 0x2F]);
        body.AddRange([0x01, 0x00]);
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
        return Ethernet(0x0800, Ipv4(6, [10, 0, 0, 1], [10, 0, 0, 2], Tcp(54321, 443, record)));
    }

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
