namespace NetLens.Services.Proxy;

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using NetLens.Kernel.Models;

/// <summary>
/// 代理明文连接的合成 TCP 帧构造器：把一条代理连接的握手、双向明文块与关闭编码为以太网/IPv4/TCP 帧
/// （客户端 192.0.2.10，服务端按主机名确定性映射到 198.18.0.0/15），序号/确认号与校验和按规范推进。
/// 帧的 <see cref="RawPacket.SourceSequence"/> 由调用方统一分配，此处置 0。
/// </summary>
internal sealed class ProxyConnectionFrames
{
    private const int MaxSegmentPayload = 1400;
    private const byte FlagFin = 0x01;
    private const byte FlagSyn = 0x02;
    private const byte FlagPush = 0x08;
    private const byte FlagAck = 0x10;
    private const int EthernetLength = 14;
    private const int IpHeaderLength = 20;
    private const int TcpHeaderLength = 20;

    private static readonly byte[] ClientIp = [192, 0, 2, 10];
    private static readonly byte[] ClientMac = [0x02, 0x00, 0x00, 0x00, 0x00, 0x01];
    private static readonly byte[] ServerMac = [0x02, 0x00, 0x00, 0x00, 0x00, 0x02];

    private readonly Endpoint _client;
    private readonly Endpoint _server;
    private uint _clientSeq = 1000;
    private uint _serverSeq = 5000;
    private ushort _ipId = 1;

    /// <summary>构造连接帧构造器。</summary>
    /// <param name="host">上游主机（IP 或域名）。</param>
    /// <param name="port">上游端口。</param>
    /// <param name="clientPort">合成客户端端口。</param>
    public ProxyConnectionFrames(string host, int port, ushort clientPort)
    {
        _client = new Endpoint(ClientIp, ClientMac, clientPort);
        _server = new Endpoint(ResolveServerIp(host), ServerMac, (ushort)(port is > 0 and <= 65535 ? port : 80));
    }

    /// <summary>连接是否已收尾（关闭后不再产出数据帧）。</summary>
    public bool Closed { get; private set; }

    /// <summary>三次握手：SYN、SYN-ACK、ACK。</summary>
    /// <param name="at">时间戳。</param>
    public IReadOnlyList<RawPacket> Handshake(DateTimeOffset at) =>
    [
        Emit(PacketDirection.Outbound, FlagSyn, ReadOnlySpan<byte>.Empty, at),
        Emit(PacketDirection.Inbound, FlagSyn | FlagAck, ReadOnlySpan<byte>.Empty, at),
        Emit(PacketDirection.Outbound, FlagAck, ReadOnlySpan<byte>.Empty, at),
    ];

    /// <summary>把明文块切分为 PSH+ACK 数据帧（每段最多 1400 字节）。</summary>
    /// <param name="direction">数据方向（<see cref="PacketDirection.Outbound"/> 为客户端→上游）。</param>
    /// <param name="data">明文字节块。</param>
    /// <param name="at">时间戳。</param>
    public IReadOnlyList<RawPacket> Data(PacketDirection direction, ReadOnlyMemory<byte> data, DateTimeOffset at)
    {
        var frames = new List<RawPacket>();
        if (Closed || data.IsEmpty)
        {
            return frames;
        }

        var span = data.Span;
        for (var offset = 0; offset < span.Length; offset += MaxSegmentPayload)
        {
            var length = Math.Min(MaxSegmentPayload, span.Length - offset);
            frames.Add(Emit(direction, FlagPush | FlagAck, span.Slice(offset, length), at));
        }

        return frames;
    }

    /// <summary>四次挥手：客户端 FIN、服务端 FIN-ACK、客户端 ACK。</summary>
    /// <param name="at">时间戳。</param>
    public IReadOnlyList<RawPacket> Close(DateTimeOffset at)
    {
        Closed = true;
        return
        [
            Emit(PacketDirection.Outbound, FlagFin | FlagAck, ReadOnlySpan<byte>.Empty, at),
            Emit(PacketDirection.Inbound, FlagFin | FlagAck, ReadOnlySpan<byte>.Empty, at),
            Emit(PacketDirection.Outbound, FlagAck, ReadOnlySpan<byte>.Empty, at),
        ];
    }

    private RawPacket Emit(PacketDirection direction, byte flags, ReadOnlySpan<byte> payload, DateTimeOffset at)
    {
        var outbound = direction == PacketDirection.Outbound;
        var source = outbound ? _client : _server;
        var destination = outbound ? _server : _client;
        var seq = outbound ? _clientSeq : _serverSeq;
        var ack = outbound ? _serverSeq : _clientSeq;
        var frame = BuildFrame(new Segment(source, destination, seq, ack, flags), payload, at, direction, _ipId++);
        var advance = (uint)(payload.Length + ((flags & (FlagSyn | FlagFin)) != 0 ? 1 : 0));
        if (outbound)
        {
            _clientSeq += advance;
        }
        else
        {
            _serverSeq += advance;
        }

        return frame;
    }

    private static RawPacket BuildFrame(in Segment segment, ReadOnlySpan<byte> payload, DateTimeOffset at, PacketDirection direction, ushort ipId)
    {
        var totalLength = EthernetLength + IpHeaderLength + TcpHeaderLength + payload.Length;
        var frame = new byte[totalLength];

        // 以太网头：目的 MAC + 源 MAC + IPv4 类型。
        segment.Destination.Mac.CopyTo(frame, 0);
        segment.Source.Mac.CopyTo(frame, 6);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12, 2), 0x0800);

        // IPv4 头（20 字节，无选项）。
        var ip = frame.AsSpan(EthernetLength, IpHeaderLength);
        ip[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(ip[2..4], (ushort)(IpHeaderLength + TcpHeaderLength + payload.Length));
        BinaryPrimitives.WriteUInt16BigEndian(ip[4..6], ipId);
        BinaryPrimitives.WriteUInt16BigEndian(ip[6..8], 0x4000);
        ip[8] = 64;
        ip[9] = 6;
        segment.Source.Ip.CopyTo(ip[12..16]);
        segment.Destination.Ip.CopyTo(ip[16..20]);
        BinaryPrimitives.WriteUInt16BigEndian(ip[10..12], Checksum(ip));

        // TCP 头（20 字节）。
        var tcpOffset = EthernetLength + IpHeaderLength;
        var tcp = frame.AsSpan(tcpOffset, TcpHeaderLength);
        BinaryPrimitives.WriteUInt16BigEndian(tcp[0..2], segment.Source.Port);
        BinaryPrimitives.WriteUInt16BigEndian(tcp[2..4], segment.Destination.Port);
        BinaryPrimitives.WriteUInt32BigEndian(tcp[4..8], segment.Seq);
        BinaryPrimitives.WriteUInt32BigEndian(tcp[8..12], segment.Ack);
        tcp[12] = 0x50;
        tcp[13] = segment.Flags;
        BinaryPrimitives.WriteUInt16BigEndian(tcp[14..16], 65535);
        payload.CopyTo(frame.AsSpan(tcpOffset + TcpHeaderLength));

        // TCP 校验和：伪首部（源 IP、目的 IP、0、协议号 6、TCP 长度）+ TCP 段。
        Span<byte> pseudo = stackalloc byte[12];
        segment.Source.Ip.CopyTo(pseudo[0..4]);
        segment.Destination.Ip.CopyTo(pseudo[4..8]);
        pseudo[8] = 0;
        pseudo[9] = 6;
        BinaryPrimitives.WriteUInt16BigEndian(pseudo[10..12], (ushort)(TcpHeaderLength + payload.Length));
        var tcpSum = Checksum(pseudo, frame.AsSpan(tcpOffset, TcpHeaderLength + payload.Length));
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(tcpOffset + 16, 2), tcpSum);

        return new RawPacket(
            Data: frame,
            LinkType: 1,
            Timestamp: at,
            OriginalLength: frame.Length,
            Direction: direction,
            SourceKind: CaptureSourceKind.Proxy);
    }

    private static byte[] ResolveServerIp(string host)
    {
        var text = (host ?? string.Empty).Trim().Trim('[', ']');
        if (IPAddress.TryParse(text, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetwork)
        {
            return parsed.GetAddressBytes();
        }

        // 域名：FNV-1a 32 位确定性映射到 198.18.0.0/15（RFC 2544 基准测试网段，不指向真实主机）。
        var hash = 2166136261u;
        foreach (var character in text.ToLowerInvariant())
        {
            hash ^= character;
            hash *= 16777619u;
        }

        return [198, (byte)(18 + ((hash >> 8) & 1)), (byte)((hash >> 16) & 0xFF), (byte)(hash & 0xFF)];
    }

    private static ushort Checksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        var index = 0;
        while (index + 1 < data.Length)
        {
            sum += (uint)((data[index] << 8) | data[index + 1]);
            index += 2;
        }

        if (index < data.Length)
        {
            sum += (uint)(data[index] << 8);
        }

        while ((sum >> 16) != 0)
        {
            sum = (sum & 0xFFFF) + (sum >> 16);
        }

        return (ushort)~sum;
    }

    private static ushort Checksum(ReadOnlySpan<byte> pseudoHeader, ReadOnlySpan<byte> segment)
    {
        // 伪首部长度恒为偶数（12 字节），两段可顺序累加，奇数尾部补零只影响整段末尾。
        var sum = AddWords(0, pseudoHeader);
        sum = AddWords(sum, segment);
        while ((sum >> 16) != 0)
        {
            sum = (sum & 0xFFFF) + (sum >> 16);
        }

        return (ushort)~sum;
    }

    private static uint AddWords(uint sum, ReadOnlySpan<byte> data)
    {
        var index = 0;
        while (index + 1 < data.Length)
        {
            sum += (uint)((data[index] << 8) | data[index + 1]);
            index += 2;
        }

        if (index < data.Length)
        {
            sum += (uint)(data[index] << 8);
        }

        return sum;
    }

    private readonly record struct Endpoint(byte[] Ip, byte[] Mac, ushort Port);

    private readonly record struct Segment(Endpoint Source, Endpoint Destination, uint Seq, uint Ack, byte Flags);
}
