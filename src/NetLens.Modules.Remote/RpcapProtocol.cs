namespace NetLens.Modules.Remote;

using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>rpcap 帧读写、负载编解码与连接建立（不持有抓包会话状态）。字段全部为大端。</summary>
internal static class RpcapProtocol
{
    private const byte Version = 0;

    /// <summary>单帧负载上限：防止对端声明超大长度导致分配失控（snaplen 最大 256 KB 再加头部余量）。</summary>
    private const int MaxFrameBytes = 4 * 1024 * 1024;

    /// <summary>建立到 rpcapd 的 TCP 连接（控制与数据连接共用），失败转结构化错误。</summary>
    public static async Task<TcpClient> ConnectAsync(string host, int port, TimeSpan? timeout, CancellationToken ct)
    {
        var socket = new TcpClient();
        var connected = false;
        try
        {
            using var cts = CreateTimeoutToken(timeout, ct);
            await socket.ConnectAsync(host, port, cts?.Token ?? ct).ConfigureAwait(false);
            connected = true;
            return socket;
        }
        catch (SocketException ex)
        {
            throw Failure(ErrorKind.Network, "remote.rpcap.connect_failed", $"连接 rpcapd {host}:{port} 失败：{ex.Message}", "确认 rpcapd 已启动、端口正确且允许本机访问。");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw Failure(ErrorKind.Timeout, "remote.rpcap.connect_timeout", $"连接 rpcapd {host}:{port} 超时。", "检查网络与 rpcapd 监听地址。");
        }
        finally
        {
            if (!connected)
            {
                socket.Dispose();
            }
        }
    }

    /// <summary>发送一帧：8 字节头（ver / type / value / plen）+ 负载。</summary>
    public static async Task SendAsync(NetworkStream stream, byte type, ushort value, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        var header = new byte[8];
        header[0] = Version;
        header[1] = type;
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(2), value);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), (uint)payload.Length);
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        if (!payload.IsEmpty)
        {
            await stream.WriteAsync(payload, ct).ConfigureAwait(false);
        }
    }

    /// <summary>读取一帧消息头；<paramref name="allowEof"/> 为真时对端正常关闭返回 <c>null</c>。</summary>
    public static async Task<RpcapHeader?> ReceiveHeaderAsync(NetworkStream stream, bool allowEof, CancellationToken ct)
    {
        var buffer = new byte[8];
        var read = await ReadExactAsync(stream, buffer, ct).ConfigureAwait(false);
        if (read == 0)
        {
            if (allowEof)
            {
                return null;
            }

            throw Protocol("rpcap 连接已被对端关闭。");
        }

        if (read != buffer.Length)
        {
            throw Protocol("rpcap 消息头不完整。");
        }

        return new RpcapHeader(
            buffer[1],
            BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(2)),
            BinaryPrimitives.ReadUInt32BigEndian(buffer.AsSpan(4)));
    }

    /// <summary>按长度读取负载；长度超过上限或提前断开都视为协议错误。</summary>
    public static async Task<byte[]> ReadPayloadAsync(NetworkStream stream, uint plen, CancellationToken ct)
    {
        if (plen > MaxFrameBytes)
        {
            throw Protocol($"rpcap 负载过大：{plen} 字节。");
        }

        var payload = new byte[(int)plen];
        if (payload.Length > 0 && await ReadExactAsync(stream, payload, ct).ConfigureAwait(false) != payload.Length)
        {
            throw Protocol("rpcap 负载不完整。");
        }

        return payload;
    }

    /// <summary>跳过一个不关心的帧的负载。</summary>
    public static async Task DiscardAsync(NetworkStream stream, uint plen, CancellationToken ct)
    {
        if (plen > 0)
        {
            _ = await ReadPayloadAsync(stream, plen, ct).ConfigureAwait(false);
        }
    }

    /// <summary>校验回复类型。</summary>
    public static void Expect(RpcapHeader header, byte expectedType)
    {
        if (header.Type != expectedType)
        {
            throw Protocol($"rpcap 回复类型不符：期望 0x{expectedType:X2}，实际 0x{header.Type:X2}。");
        }
    }

    /// <summary>读取 ERROR 帧负载并转成结构化异常（不回显凭据）。</summary>
    public static async Task<NetLensException> ReadErrorAsync(
        NetworkStream stream,
        RpcapHeader header,
        string code,
        ErrorKind kind,
        string summary,
        CancellationToken ct)
    {
        var detail = Encoding.UTF8.GetString(await ReadPayloadAsync(stream, header.Plen, ct).ConfigureAwait(false)).TrimEnd('\0');
        return Failure(
            kind,
            code,
            $"{summary}（rpcapd 错误码 {header.Value}）：{(detail.Length == 0 ? "无详细信息" : detail)}",
            "检查 rpcapd 的认证配置、账号权限与接口名，并确认远端允许抓包。");
    }

    /// <summary>AUTH_REQ 负载：<c>rpcap_auth</c> 8 字节 + 用户名 + 密码（无 NUL，长度字段自述）。</summary>
    public static byte[] BuildAuthPayload(string user, string password)
    {
        var userBytes = Encoding.UTF8.GetBytes(user);
        var passwordBytes = Encoding.UTF8.GetBytes(password);
        var payload = new byte[8 + userBytes.Length + passwordBytes.Length];
        BinaryPrimitives.WriteUInt16BigEndian(payload, userBytes.Length == 0 && passwordBytes.Length == 0 ? (ushort)0 : (ushort)1);
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(4), (ushort)userBytes.Length);
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(6), (ushort)passwordBytes.Length);
        userBytes.CopyTo(payload, 8);
        passwordBytes.CopyTo(payload, 8 + userBytes.Length);
        return payload;
    }

    /// <summary>STARTCAP_REQ 负载：20 字节抓包参数 + 紧跟 8 字节 <c>rpcap_filter</c>（服务端总会读）。</summary>
    /// <remarks>
    /// <c>ponytail:</c> 线上过滤需要已编译的 BPF 指令表（依赖 <c>pcap_compile</c>），本批次固定 <c>nitems=0</c>；
    /// 升级路径是编译后填过滤器并另发 <c>UPDATEFILTER_REQ</c>。
    /// </remarks>
    public static byte[] BuildStartCapturePayload(int snapLen, TimeSpan readTimeout, bool promiscuous)
    {
        var payload = new byte[20];
        BinaryPrimitives.WriteUInt32BigEndian(payload, (uint)Math.Clamp(snapLen, 68, 262144));
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4), (uint)Math.Clamp(readTimeout.TotalMilliseconds, 1, 60000));
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(8), promiscuous ? (ushort)1 : (ushort)0);
        // 10..11 DLL 名长度=0（默认链路层）；12..13 portdata=0（由服务端回报）；14..15 保留。
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(12), (ushort)1);
        // 16..19 rpcap_filter：filtertype=1（BPF）、dummy=0、nitems=0（无过滤规则）。
        return payload;
    }

    /// <summary>解析 FINDALLIF_REPLY：<c>nif u16</c> + 每项 12 字节描述 + 名称 + 描述 + naddr × 512 字节地址块。</summary>
    public static List<RpcapInterface> ParseInterfaces(byte[] payload)
    {
        if (payload.Length < 2)
        {
            throw Protocol("FINDALLIF 回复过短。");
        }

        var count = BinaryPrimitives.ReadUInt16BigEndian(payload);
        var offset = 2;
        var list = new List<RpcapInterface>(count);
        for (var i = 0; i < count; i++)
        {
            if (offset + 12 > payload.Length)
            {
                throw Protocol("FINDALLIF 条目不完整。");
            }

            var nameLength = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(offset));
            var descLength = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(offset + 2));
            var flags = BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(offset + 4));
            var addressCount = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(offset + 8));
            offset += 12;

            // 每个地址是 4 个 rpcap_sockaddr（各 128 字节），本批次不解析地址，仅按长度跳过。
            var skip = addressCount * 512;
            if (offset + nameLength + descLength + skip > payload.Length)
            {
                throw Protocol("FINDALLIF 条目长度越界。");
            }

            var name = Encoding.UTF8.GetString(payload, offset, nameLength);
            offset += nameLength;
            var description = Encoding.UTF8.GetString(payload, offset, descLength);
            offset += descLength + skip;
            list.Add(new RpcapInterface(name, description, flags));
        }

        return list;
    }

    /// <summary>解析 STATS_REPLY：ifrecv / ifdrop / krnldrop / svrcapt（各 u32）。</summary>
    public static RpcapStatistics ParseStatistics(byte[] payload)
    {
        if (payload.Length < 16)
        {
            throw Protocol("STATS 回复过短。");
        }

        return new RpcapStatistics(
            BinaryPrimitives.ReadUInt32BigEndian(payload),
            BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(4)),
            BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(8)),
            BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(12)));
    }

    /// <summary>解析 PACKET 帧：20 字节 <c>rpcap_pkthdr</c> + caplen 字节；caplen 为 0 时返回 <c>null</c>。</summary>
    public static RawPacket? ParsePacket(byte[] frame, int linkType)
    {
        if (frame.Length < 20)
        {
            throw Protocol("PACKET 帧缺少包头。");
        }

        var caplen = (int)BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(8));
        if (caplen < 0 || caplen > frame.Length - 20)
        {
            throw Protocol("PACKET 帧声明的长度与负载不符。");
        }

        if (caplen == 0)
        {
            return null;
        }

        var seconds = BinaryPrimitives.ReadUInt32BigEndian(frame);
        var micros = BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(4));
        var original = (int)BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(12));
        var ordinal = BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(16));
        return new RawPacket(
            frame.AsMemory(20, caplen),
            LinkType: linkType,
            InterfaceId: 0,
            Timestamp: DateTimeOffset.FromUnixTimeSeconds(seconds).AddTicks(micros * 10L),
            OriginalLength: original > caplen ? original : caplen,
            SourceKind: CaptureSourceKind.Rpcap,
            SourceSequence: ordinal,
            SourceIndex: (int)ordinal);
    }

    /// <summary>协议不符异常（对端不是兼容 rpcapd）。</summary>
    public static NetLensException Protocol(string message) =>
        new(new ErrorInfo(ErrorKind.Internal, "remote.rpcap.protocol", message, Hint: "对端不是兼容的 rpcapd，或链路上的中间设备改写了协议。"));

    /// <summary>构造结构化异常。</summary>
    public static NetLensException Failure(ErrorKind kind, string code, string message, string? hint = null) =>
        new(new ErrorInfo(kind, code, message, Hint: hint));

    private static CancellationTokenSource? CreateTimeoutToken(TimeSpan? timeout, CancellationToken ct)
    {
        if (timeout is not { } value || value <= TimeSpan.Zero)
        {
            return null;
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(value);
        return cts;
    }

    private static async Task<int> ReadExactAsync(NetworkStream stream, Memory<byte> buffer, CancellationToken ct)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[total..], ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }
}
