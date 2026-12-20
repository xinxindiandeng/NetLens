namespace NetLens.Services.Tests;

using System.Buffers.Binary;
using System.Text;

/// <summary>测试夹具：在内存中构造 pcap 文件与 Ethernet/IPv4/TCP/UDP/HTTP/DNS 报文（无外部二进制依赖）。</summary>
internal static class PcapFixture
{
    public static byte[] BuildPcap(IReadOnlyList<(DateTimeOffset Timestamp, byte[] Frame)> packets)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(0xA1B2C3D4u);
        writer.Write((ushort)2);
        writer.Write((ushort)4);
        writer.Write(0);
        writer.Write(0);
        writer.Write(262144);
        writer.Write(1);
        foreach (var (timestamp, frame) in packets)
        {
            var micros = (uint)(timestamp.ToUnixTimeMilliseconds() % 1000 * 1000);
            writer.Write((uint)timestamp.ToUnixTimeSeconds());
            writer.Write(micros);
            writer.Write((uint)frame.Length);
            writer.Write((uint)frame.Length);
            writer.Write(frame);
        }

        writer.Flush();
        return stream.ToArray();
    }

    public static byte[] HttpGetFrame()
    {
        var http = Encoding.ASCII.GetBytes("GET /index.html HTTP/1.1\r\nHost: example.com\r\nUser-Agent: netlens-test\r\n\r\n");
        return TcpFrame([10, 0, 0, 1], [10, 0, 0, 2], 12345, 80, 1000, 0, 0x18, http);
    }

    /// <summary>构造任意源/目的与序号/标志的 TCP 帧（Ethernet/IPv4/TCP）。</summary>
    public static byte[] TcpFrame(
        byte[] srcIp,
        byte[] dstIp,
        ushort srcPort,
        ushort dstPort,
        uint sequence,
        uint acknowledgment,
        byte flags,
        byte[] payload)
    {
        return Ethernet(0x0800, Ipv4(6, srcIp, dstIp, Tcp(srcPort, dstPort, sequence, acknowledgment, flags, payload)));
    }

    /// <summary>构造任意源/目的与端口的 UDP 帧（Ethernet/IPv4/UDP）。</summary>
    public static byte[] UdpFrame(byte[] srcIp, byte[] dstIp, ushort srcPort, ushort dstPort, byte[] payload) =>
        Ethernet(0x0800, Ipv4(17, srcIp, dstIp, Udp(srcPort, dstPort, payload)));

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

    private static byte[] Tcp(ushort srcPort, ushort dstPort, byte flags, byte[] payload) =>
        Tcp(srcPort, dstPort, 1000, 0, flags, payload);

    private static byte[] Tcp(ushort srcPort, ushort dstPort, uint sequence, uint acknowledgment, byte flags, byte[] payload)
    {
        var segment = new byte[20 + payload.Length];
        BinaryPrimitives.WriteUInt16BigEndian(segment, srcPort);
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), dstPort);
        BinaryPrimitives.WriteUInt32BigEndian(segment.AsSpan(4), sequence);
        BinaryPrimitives.WriteUInt32BigEndian(segment.AsSpan(8), acknowledgment);
        segment[12] = 0x50;
        segment[13] = flags;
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
