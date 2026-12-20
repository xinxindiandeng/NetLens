namespace NetLens.Modules.Storage;

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NetLens.Kernel.Models;

/// <summary>
/// HAR 回放编码器（M08）：把 <see cref="HarImportEntry"/> 重建为以太网/IPv4/TCP 抓包帧，使导入的 HAR 直接走现有
/// 解析 → 流 → HTTP 事务 → 查询/搜索/导出全链路（而非旁路写库）。
/// </summary>
/// <remarks>
/// 每条 HAR 事务编码为一条独立 TCP 连接（三次握手 + 请求分段 + 响应分段 + 四次挥手），序号/确认号与校验和均按规范计算；
/// 服务器地址优先取 <c>serverIPAddress</c>，否则取 URL 主机 IP，主机名为域名时按 FNV-1a 确定性映射到 198.18.0.0/15。
/// 时间戳严格不回退（按 startedDateTime 排序后单调收敛），保证导出/查询按 Sequence 顺序与时间一致。
/// </remarks>
public sealed class HarReplayEncoder
{
    private const int MaxSegmentPayload = 1400;
    private const int ClientPortBase = 40000;
    private const long MsTicks = TimeSpan.TicksPerMillisecond;

    private static readonly byte[] ClientIp = [192, 0, 2, 10];
    private static readonly byte[] ClientMac = [0x02, 0x00, 0x00, 0x00, 0x00, 0x01];
    private static readonly byte[] ServerMac = [0x02, 0x00, 0x00, 0x00, 0x00, 0x02];

    private static readonly HashSet<string> DroppedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "content-length", "transfer-encoding", "connection", "proxy-connection", "keep-alive", "upgrade", "expect", "te", "trailer",
    };

    /// <summary>把 HAR 条目重建为按回放顺序排列的原始包序列。</summary>
    public static IReadOnlyList<RawPacket> BuildPackets(IReadOnlyList<HarImportEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var ordered = entries
            .Select((entry, index) => (Entry: entry, Index: index))
            .OrderBy(item => item.Entry.StartedAt.UtcTicks)
            .ThenBy(item => item.Index)
            .ToList();

        var packets = new List<RawPacket>(ordered.Count * 12);
        long cursorTicks = long.MinValue;
        ushort ipId = 1;
        long sourceSequence = 0;
        for (var i = 0; i < ordered.Count; i++)
        {
            EncodeEntry(ordered[i].Entry, i, packets, ref cursorTicks, ref ipId, ref sourceSequence);
        }

        return packets;
    }

    private static void EncodeEntry(
        HarImportEntry entry,
        int index,
        List<RawPacket> sink,
        ref long cursorTicks,
        ref ushort ipId,
        ref long sourceSequence)
    {
        var clientPort = (ushort)(ClientPortBase + (index % 20000));
        var serverPort = (ushort)(entry.Url.Port is > 0 and <= 65535 ? entry.Url.Port : 80);
        var serverIp = ResolveServerIp(entry);
        var requestBytes = BuildRequestBytes(entry);
        var responseBytes = BuildResponseBytes(entry);

        var startTicks = entry.StartedAt.UtcTicks;
        var synAt = Stamp(ref cursorTicks, startTicks);
        var handshakeAt = Stamp(ref cursorTicks, startTicks + MsTicks);
        var requestAt = Stamp(ref cursorTicks, startTicks + 2 * MsTicks);
        var responseAt = Stamp(ref cursorTicks, requestAt + Math.Max(entry.Wait.Ticks, MsTicks));
        var closeAt = Stamp(ref cursorTicks, responseAt + MsTicks);
        var finalAckAt = Stamp(ref cursorTicks, responseAt + 2 * MsTicks);

        uint clientSeq = 1000;
        uint serverSeq = 5000;

        // 三次握手：SYN 占 1 个序号，SYN-ACK 占 1 个序号。
        sink.Add(Frame(ClientIp, ClientMac, serverIp, ServerMac, clientPort, serverPort, clientSeq, 0, 0x02, ReadOnlySpan<byte>.Empty, synAt, PacketDirection.Outbound, ref ipId, ref sourceSequence));
        clientSeq++;
        sink.Add(Frame(serverIp, ServerMac, ClientIp, ClientMac, serverPort, clientPort, serverSeq, clientSeq, 0x12, ReadOnlySpan<byte>.Empty, handshakeAt, PacketDirection.Inbound, ref ipId, ref sourceSequence));
        serverSeq++;
        sink.Add(Frame(ClientIp, ClientMac, serverIp, ServerMac, clientPort, serverPort, clientSeq, serverSeq, 0x10, ReadOnlySpan<byte>.Empty, handshakeAt, PacketDirection.Outbound, ref ipId, ref sourceSequence));

        // 请求分段（PSH+ACK），每段最多 1400 字节负载。
        foreach (var chunk in Chunk(requestBytes))
        {
            sink.Add(Frame(ClientIp, ClientMac, serverIp, ServerMac, clientPort, serverPort, clientSeq, serverSeq, 0x18, chunk, requestAt, PacketDirection.Outbound, ref ipId, ref sourceSequence));
            clientSeq += (uint)chunk.Length;
        }

        // 响应分段（PSH+ACK）；无响应的事务不发送任何服务端字节，由现有拼装器产出一条“无响应”事务。
        foreach (var chunk in Chunk(responseBytes))
        {
            sink.Add(Frame(serverIp, ServerMac, ClientIp, ClientMac, serverPort, clientPort, serverSeq, clientSeq, 0x18, chunk, responseAt, PacketDirection.Inbound, ref ipId, ref sourceSequence));
            serverSeq += (uint)chunk.Length;
        }

        // 四次挥手：FIN 各占 1 个序号，末尾 ACK 关闭连接。
        sink.Add(Frame(ClientIp, ClientMac, serverIp, ServerMac, clientPort, serverPort, clientSeq, serverSeq, 0x11, ReadOnlySpan<byte>.Empty, closeAt, PacketDirection.Outbound, ref ipId, ref sourceSequence));
        clientSeq++;
        sink.Add(Frame(serverIp, ServerMac, ClientIp, ClientMac, serverPort, clientPort, serverSeq, clientSeq, 0x11, ReadOnlySpan<byte>.Empty, closeAt, PacketDirection.Inbound, ref ipId, ref sourceSequence));
        serverSeq++;
        sink.Add(Frame(ClientIp, ClientMac, serverIp, ServerMac, clientPort, serverPort, clientSeq, serverSeq, 0x10, ReadOnlySpan<byte>.Empty, finalAckAt, PacketDirection.Outbound, ref ipId, ref sourceSequence));
    }

    private static long Stamp(ref long cursorTicks, long candidateTicks)
    {
        if (candidateTicks < cursorTicks)
        {
            candidateTicks = cursorTicks;
        }

        cursorTicks = candidateTicks;
        return candidateTicks;
    }

    private static IEnumerable<byte[]> Chunk(byte[] data)
    {
        for (var offset = 0; offset < data.Length; offset += MaxSegmentPayload)
        {
            var length = Math.Min(MaxSegmentPayload, data.Length - offset);
            yield return data.AsSpan(offset, length).ToArray();
        }
    }

    private static byte[] BuildRequestBytes(HarImportEntry entry)
    {
        var target = string.IsNullOrEmpty(entry.Url.PathAndQuery) ? "/" : entry.Url.PathAndQuery;
        var head = new StringBuilder();
        head.Append(entry.Method).Append(' ').Append(target).Append(' ').Append(entry.RequestHttpVersion).Append("\r\n");
        var hasHost = false;
        foreach (var header in entry.RequestHeaders)
        {
            if (DroppedHeaders.Contains(header.Key))
            {
                continue;
            }

            if (string.Equals(header.Key, "Host", StringComparison.OrdinalIgnoreCase))
            {
                hasHost = true;
            }

            head.Append(header.Key).Append(": ").Append(header.Value).Append("\r\n");
        }

        if (!hasHost)
        {
            var authority = entry.Url.IsDefaultPort ? entry.Url.Host : $"{entry.Url.Host}:{entry.Url.Port}";
            head.Append("Host: ").Append(authority).Append("\r\n");
        }

        if (entry.RequestBody.Length > 0)
        {
            head.Append("Content-Length: ").Append(entry.RequestBody.Length).Append("\r\n");
        }

        head.Append("\r\n");
        var headBytes = Encoding.UTF8.GetBytes(head.ToString());
        if (entry.RequestBody.Length == 0)
        {
            return headBytes;
        }

        var result = new byte[headBytes.Length + entry.RequestBody.Length];
        headBytes.CopyTo(result, 0);
        entry.RequestBody.CopyTo(result, headBytes.Length);
        return result;
    }

    private static byte[] BuildResponseBytes(HarImportEntry entry)
    {
        if (!entry.HasResponse)
        {
            return [];
        }

        var noBodyStatus = entry.StatusCode is >= 100 and < 200 or 204 or 304;
        var isHead = string.Equals(entry.Method, "HEAD", StringComparison.Ordinal);
        byte[] body = noBodyStatus || isHead ? Array.Empty<byte>() : entry.ResponseBody;

        var head = new StringBuilder();
        head.Append(entry.ResponseHttpVersion).Append(' ').Append(entry.StatusCode).Append(' ').Append(entry.StatusText).Append("\r\n");
        foreach (var header in entry.ResponseHeaders)
        {
            if (DroppedHeaders.Contains(header.Key))
            {
                continue;
            }

            head.Append(header.Key).Append(": ").Append(header.Value).Append("\r\n");
        }

        if (isHead)
        {
            // HEAD 响应没有消息体，但应保留原始 Content-Length 表示真实资源长度；缺失时补 0。
            if (!entry.ResponseHeaders.Any(header => string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase)))
            {
                head.Append("Content-Length: ").Append(entry.ResponseBody.Length).Append("\r\n");
            }
        }
        else if (!noBodyStatus)
        {
            // 显式长度（含 0）让 HTTP 拼装器无需等待连接关闭即可完成报文。
            head.Append("Content-Length: ").Append(body.Length).Append("\r\n");
        }

        head.Append("\r\n");
        var headBytes = Encoding.UTF8.GetBytes(head.ToString());
        if (body.Length == 0)
        {
            return headBytes;
        }

        var result = new byte[headBytes.Length + body.Length];
        headBytes.CopyTo(result, 0);
        body.CopyTo(result, headBytes.Length);
        return result;
    }

    private static byte[] ResolveServerIp(HarImportEntry entry)
    {
        if (entry.ServerIpAddress is { Length: > 0 } explicitIp &&
            IPAddress.TryParse(explicitIp, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetwork)
        {
            return parsed.GetAddressBytes();
        }

        if (IPAddress.TryParse(entry.Url.Host, out var hostIp) && hostIp.AddressFamily == AddressFamily.InterNetwork)
        {
            return hostIp.GetAddressBytes();
        }

        // 域名：FNV-1a 32 位确定性映射到 198.18.0.0/15（RFC 2544 基准测试网段，不指向真实主机）。
        var hash = 2166136261u;
        foreach (var character in entry.Url.Host.ToLowerInvariant())
        {
            hash ^= character;
            hash *= 16777619u;
        }

        return [198, (byte)(18 + ((hash >> 8) & 1)), (byte)((hash >> 16) & 0xFF), (byte)(hash & 0xFF)];
    }

    private static RawPacket Frame(
        byte[] srcIp,
        byte[] srcMac,
        byte[] dstIp,
        byte[] dstMac,
        ushort srcPort,
        ushort dstPort,
        uint seq,
        uint ack,
        byte flags,
        ReadOnlySpan<byte> payload,
        long timestampTicks,
        PacketDirection direction,
        ref ushort ipId,
        ref long sourceSequence)
    {
        const int EthernetLength = 14;
        const int IpHeaderLength = 20;
        const int TcpHeaderLength = 20;
        var totalLength = EthernetLength + IpHeaderLength + TcpHeaderLength + payload.Length;
        var frame = new byte[totalLength];

        // 以太网头：目的 MAC + 源 MAC + IPv4 类型。
        dstMac.CopyTo(frame, 0);
        srcMac.CopyTo(frame, 6);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12, 2), 0x0800);

        // IPv4 头（20 字节，无选项）。
        var ip = frame.AsSpan(EthernetLength, IpHeaderLength);
        ip[0] = 0x45;
        ip[1] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(ip[2..4], (ushort)(IpHeaderLength + TcpHeaderLength + payload.Length));
        BinaryPrimitives.WriteUInt16BigEndian(ip[4..6], ipId++);
        BinaryPrimitives.WriteUInt16BigEndian(ip[6..8], 0x4000);
        ip[8] = 64;
        ip[9] = 6;
        srcIp.CopyTo(ip[12..16]);
        dstIp.CopyTo(ip[16..20]);
        BinaryPrimitives.WriteUInt16BigEndian(ip[10..12], Checksum(ip));

        // TCP 头（20 字节）。
        var tcpOffset = EthernetLength + IpHeaderLength;
        var tcp = frame.AsSpan(tcpOffset, TcpHeaderLength);
        BinaryPrimitives.WriteUInt16BigEndian(tcp[0..2], srcPort);
        BinaryPrimitives.WriteUInt16BigEndian(tcp[2..4], dstPort);
        BinaryPrimitives.WriteUInt32BigEndian(tcp[4..8], seq);
        BinaryPrimitives.WriteUInt32BigEndian(tcp[8..12], ack);
        tcp[12] = 0x50;
        tcp[13] = flags;
        BinaryPrimitives.WriteUInt16BigEndian(tcp[14..16], 65535);
        tcp[18] = 0;
        tcp[19] = 0;
        payload.CopyTo(frame.AsSpan(tcpOffset + TcpHeaderLength));

        // TCP 校验和：伪首部（源 IP、目的 IP、0、协议号 6、TCP 长度）+ TCP 段。
        Span<byte> pseudo = stackalloc byte[12];
        srcIp.CopyTo(pseudo[0..4]);
        dstIp.CopyTo(pseudo[4..8]);
        pseudo[8] = 0;
        pseudo[9] = 6;
        BinaryPrimitives.WriteUInt16BigEndian(pseudo[10..12], (ushort)(TcpHeaderLength + payload.Length));
        var tcpSum = Checksum(pseudo, frame.AsSpan(tcpOffset, TcpHeaderLength + payload.Length));
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(tcpOffset + 16, 2), tcpSum);

        return new RawPacket(
            Data: frame,
            LinkType: 1,
            InterfaceId: 0,
            Timestamp: new DateTimeOffset(timestampTicks, TimeSpan.Zero),
            OriginalLength: frame.Length,
            Direction: direction,
            SourceKind: CaptureSourceKind.File,
            SourceSequence: sourceSequence++);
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
        // 伪首部长度恒为偶数（12 字节），因此两段可顺序累加，奇数尾部补零只影响整段末尾。
        uint sum = 0;
        sum = AddWords(sum, pseudoHeader);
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
}
