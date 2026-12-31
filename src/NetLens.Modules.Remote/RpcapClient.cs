namespace NetLens.Modules.Remote;

using System.Buffers.Binary;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using static NetLens.Modules.Remote.RpcapProtocol;

/// <summary>
/// rpcap 协议客户端（协议版本 0、明文 TCP）：AUTH → FINDALLIF → OPEN → STARTCAP，再从数据连接读取 PACKET 帧。
/// </summary>
/// <remarks>
/// 采用 libpcap 默认的被动模式：控制连接只跑命令，服务端在 STARTCAP_REPLY 回报数据端口，客户端另开一条 TCP 连接收包。
/// 帧读写与负载编解码见 <see cref="RpcapProtocol"/>；只实现明文，TLS（rpcaps://）、UDP 数据通道、UPDATEFILTER 不在本批次范围。
/// </remarks>
public sealed class RpcapClient : IAsyncDisposable
{
    private const byte MsgError = 1;
    private const byte MsgFindAllIfReq = 2;
    private const byte MsgOpenReq = 3;
    private const byte MsgStartCapReq = 4;
    private const byte MsgClose = 6;
    private const byte MsgPacket = 7;
    private const byte MsgAuthReq = 8;
    private const byte MsgStatsReq = 9;
    private const byte MsgEndCapReq = 10;
    private const byte MsgFindAllIfReply = 0x82;
    private const byte MsgOpenReply = 0x83;
    private const byte MsgStartCapReply = 0x84;
    private const byte MsgAuthReply = 0x88;
    private const byte MsgStatsReply = 0x89;
    private const byte MsgEndCapReply = 0x8A;

    private readonly string _host;
    private readonly int _port;
    private readonly string _user;
    private readonly string _password;
    private readonly TimeSpan? _timeout;
    private TcpClient? _control;
    private NetworkStream? _controlStream;
    private TcpClient? _data;
    private NetworkStream? _dataStream;
    private int _linkType = 1;

    private RpcapClient(RpcapOptions options)
    {
        _host = options.Host;
        _port = options.Port;
        _user = options.User ?? string.Empty;
        _password = options.Password ?? string.Empty;
        _timeout = options.Timeout;
    }

    /// <summary>OPEN_REPLY 回报的链路类型（用于构造 <see cref="RawPacket"/>）。</summary>
    public int LinkType => _linkType;

    /// <summary>连接 rpcapd 并完成认证；任一步失败都释放底层连接并抛结构化错误。</summary>
    /// <param name="options">rpcap 选项。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task<RpcapClient> ConnectAsync(RpcapOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Host);
        var client = new RpcapClient(options);
        var connected = false;
        try
        {
            client._control = await RpcapProtocol.ConnectAsync(options.Host, options.Port, options.Timeout, ct).ConfigureAwait(false);
            client._controlStream = client._control.GetStream();
            await client.AuthenticateAsync(ct).ConfigureAwait(false);
            connected = true;
            return client;
        }
        finally
        {
            if (!connected)
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>枚举远端全部可抓包接口。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<IReadOnlyList<RpcapInterface>> FindAllInterfacesAsync(CancellationToken ct)
    {
        var stream = RequireControl();
        await SendAsync(stream, MsgFindAllIfReq, 0, ReadOnlyMemory<byte>.Empty, ct).ConfigureAwait(false);
        var header = await ReadReplyHeaderAsync(stream, MsgFindAllIfReply, "枚举接口", "remote.rpcap.error", ErrorKind.Network, ct)
            .ConfigureAwait(false);
        var payload = await ReadPayloadAsync(stream, header.Plen, ct).ConfigureAwait(false);
        return ParseInterfaces(payload);
    }

    /// <summary>打开指定接口，返回链路类型。</summary>
    /// <param name="interfaceName">接口名（FINDALLIF 返回值或用户指定）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<int> OpenAsync(string interfaceName, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(interfaceName);
        var stream = RequireControl();
        // OPEN_REQ 负载只发接口名字节、不带 NUL，plen 即名称长度。
        var name = Encoding.UTF8.GetBytes(interfaceName);
        await SendAsync(stream, MsgOpenReq, 0, name, ct).ConfigureAwait(false);
        var header = await ReadReplyHeaderAsync(
            stream,
            MsgOpenReply,
            $"打开远端接口 {interfaceName}",
            "remote.rpcap.open_failed",
            ErrorKind.Network,
            ct).ConfigureAwait(false);
        var payload = await ReadPayloadAsync(stream, header.Plen, ct).ConfigureAwait(false);
        if (payload.Length < 8)
        {
            throw Protocol("OPEN 回复过短。");
        }

        _linkType = BinaryPrimitives.ReadInt32BigEndian(payload);
        return _linkType;
    }

    /// <summary>开始抓包，并按 STARTCAP_REPLY 回报的数据端口建立数据连接。</summary>
    /// <param name="snapLen">快照长度。</param>
    /// <param name="readTimeout">服务端读取超时（决定服务端多久推一次帧）。</param>
    /// <param name="promiscuous">是否混杂模式。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task StartCaptureAsync(int snapLen, TimeSpan readTimeout, bool promiscuous, CancellationToken ct)
    {
        var stream = RequireControl();
        await SendAsync(stream, MsgStartCapReq, 0, BuildStartCapturePayload(snapLen, readTimeout, promiscuous), ct).ConfigureAwait(false);
        var header = await ReadReplyHeaderAsync(
            stream,
            MsgStartCapReply,
            "远端拒绝开始抓包",
            "remote.rpcap.start_failed",
            ErrorKind.Network,
            ct).ConfigureAwait(false);
        var reply = await ReadPayloadAsync(stream, header.Plen, ct).ConfigureAwait(false);
        if (reply.Length < 8)
        {
            throw Protocol("STARTCAP 回复过短。");
        }

        var dataPort = BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan(4));
        if (dataPort is < 1 or > 65535)
        {
            throw Protocol($"STARTCAP 回复的数据端口非法：{dataPort}。");
        }

        _data = await RpcapProtocol.ConnectAsync(_host, dataPort, _timeout, ct).ConfigureAwait(false);
        _dataStream = _data.GetStream();
    }

    /// <summary>按到达顺序读取抓包数据连接上的 PACKET 帧；对端正常关闭即结束枚举。</summary>
    /// <param name="ct">取消令牌。</param>
    public async IAsyncEnumerable<RawPacket> ReadPacketsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var stream = _dataStream ?? throw Failure(ErrorKind.Validation, "remote.rpcap.not_open", "rpcap 数据连接尚未建立。");
        while (true)
        {
            RpcapHeader? header;
            try
            {
                header = await ReceiveHeaderAsync(stream, allowEof: true, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                yield break;
            }

            if (header is not { } h)
            {
                yield break;
            }

            if (h.Type == MsgError)
            {
                throw await ReadErrorAsync(stream, h, "remote.rpcap.read_failed", ErrorKind.Network, "抓包过程中 rpcapd 报错", ct)
                    .ConfigureAwait(false);
            }

            if (h.Type != MsgPacket)
            {
                await DiscardAsync(stream, h.Plen, ct).ConfigureAwait(false);
                continue;
            }

            var frame = await ReadPayloadAsync(stream, h.Plen, ct).ConfigureAwait(false);
            if (ParsePacket(frame, _linkType) is { } packet)
            {
                yield return packet;
            }
        }
    }

    /// <summary>查询服务端统计。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<RpcapStatistics> GetStatisticsAsync(CancellationToken ct)
    {
        var stream = RequireControl();
        await SendAsync(stream, MsgStatsReq, 0, ReadOnlyMemory<byte>.Empty, ct).ConfigureAwait(false);
        var header = await ReadReplyHeaderAsync(stream, MsgStatsReply, "查询远端统计失败", "remote.rpcap.error", ErrorKind.Network, ct)
            .ConfigureAwait(false);
        return ParseStatistics(await ReadPayloadAsync(stream, header.Plen, ct).ConfigureAwait(false));
    }

    /// <summary>尽力收尾：ENDCAP → CLOSE，然后释放两条连接（对端已断开时不报错）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task CloseAsync(CancellationToken ct)
    {
        var stream = _controlStream;
        if (stream is not null)
        {
            try
            {
                await SendAsync(stream, MsgEndCapReq, 0, ReadOnlyMemory<byte>.Empty, ct).ConfigureAwait(false);
                var header = await ReceiveHeaderAsync(stream, allowEof: true, ct).ConfigureAwait(false);
                if (header is { } h && h.Type == MsgEndCapReply)
                {
                    await DiscardAsync(stream, h.Plen, ct).ConfigureAwait(false);
                }

                await SendAsync(stream, MsgClose, 0, ReadOnlyMemory<byte>.Empty, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is NetLensException or IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // 收尾尽力而为：对端已断开 / 超时 / 本地已释放都不阻塞关闭。
            }
        }

        DisposeSockets();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await CloseAsync(CancellationToken.None).ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    private async Task AuthenticateAsync(CancellationToken ct)
    {
        var stream = RequireControl();
        await SendAsync(stream, MsgAuthReq, 0, BuildAuthPayload(_user, _password), ct).ConfigureAwait(false);
        var header = await ReadReplyHeaderAsync(
            stream,
            MsgAuthReply,
            "rpcapd 拒绝认证",
            "remote.rpcap.auth_failed",
            ErrorKind.Permission,
            ct).ConfigureAwait(false);
        // AUTH_REPLY 可能是 0 字节（旧服务端）或 8 字节 rpcap_authreply（版本 / 字节序魔数），一律丢弃。
        await DiscardAsync(stream, header.Plen, ct).ConfigureAwait(false);
    }

    /// <summary>读一帧回复头：ERROR 转结构化异常，类型不符抛协议错误。</summary>
    private static async Task<RpcapHeader> ReadReplyHeaderAsync(
        NetworkStream stream,
        byte expectedType,
        string summary,
        string code,
        ErrorKind kind,
        CancellationToken ct)
    {
        var header = await ReceiveHeaderAsync(stream, allowEof: false, ct).ConfigureAwait(false)
            ?? throw Protocol($"{summary}时连接被对端关闭。");
        if (header.Type == MsgError)
        {
            throw await ReadErrorAsync(stream, header, code, kind, summary, ct).ConfigureAwait(false);
        }

        Expect(header, expectedType);
        return header;
    }

    private NetworkStream RequireControl() =>
        _controlStream ?? throw Failure(ErrorKind.Validation, "remote.rpcap.not_open", "rpcap 控制连接尚未建立。");

    private void DisposeSockets()
    {
        _dataStream?.Dispose();
        _data?.Dispose();
        _dataStream = null;
        _data = null;
        _controlStream?.Dispose();
        _control?.Dispose();
        _controlStream = null;
        _control = null;
    }
}
