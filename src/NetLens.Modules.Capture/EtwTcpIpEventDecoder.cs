namespace NetLens.Modules.Capture;

using System.Buffers.Binary;
using System.Net;
using NetLens.Kernel.Models;

/// <summary>
/// NT Kernel Logger <c>TcpIp</c> 事件数据解码器（纯字节切片 → <see cref="NetworkOwnerEvent"/>，无任何系统调用，可独立单测）。
/// </summary>
/// <remarks>
/// 结构定义来自 Windows SDK MOF 类（Microsoft Learn：TcpIp / TcpIp_SendIPV4 / TcpIp_SendIPV6 /
/// TcpIp_TypeGroup1–4）：
/// <code>
/// IPv4 Send(10):      PID@0 size@4 daddr@8(4) saddr@12(4) dport@16(2) sport@18(2) startime@20 endtime@24 seqnum@28 connid@32 = 36B
/// IPv4 Recv/Disconn(11,13,14,16,18): PID@0 size@4 daddr@8 saddr@12 dport@16 sport@18 seqnum@20 connid@24 = 28B
/// IPv4 Connect/Accept(12,15): 与上面前 20 字节布局相同（后续 mss/窗口/seqnum/connid）= 44B
/// IPv6 Send(26):      PID@0 size@4 daddr@8(16) saddr@24(16) dport@40(2) sport@42(2) startime@44 … = 60B
/// IPv6 Recv/Disconn(27,29,30,32,34): PID@0 size@4 daddr@8(16) saddr@24(16) dport@40(2) sport@42(2) … = 52B
/// IPv6 Connect/Accept(28,31): 与上面前 44 字节布局相同（后续 mss/窗口/seqnum/connid）= 68B
/// </code>
/// 地址字段在事件数据中是网络字节序的原始地址字节（4/16 字节）；端口字段按网络字节序（大端）读取；
/// PID/size 为主机字节序（小端）。只消费确定布局的前 20/44 字节，忽略尾部扩展字段，兼容同一事件类型的各版本。
/// </remarks>
internal static class EtwTcpIpEventDecoder
{
    /// <summary>IPv4 Send 事件类型（TcpIp_SendIPV4）。</summary>
    public const int SendIPv4EventType = 10;

    /// <summary>IPv4 Receive 事件类型（TcpIp_TypeGroup1）。</summary>
    public const int ReceiveIPv4EventType = 11;

    /// <summary>IPv4 Connect 事件类型（TcpIp_TypeGroup2）。</summary>
    public const int ConnectIPv4EventType = 12;

    /// <summary>IPv4 Accept 事件类型（TcpIp_TypeGroup2）。</summary>
    public const int AcceptIPv4EventType = 15;

    /// <summary>IPv6 Send 事件类型（TcpIp_SendIPV6）。</summary>
    public const int SendIPv6EventType = 26;

    /// <summary>IPv6 Receive 事件类型（TcpIp_TypeGroup3）。</summary>
    public const int ReceiveIPv6EventType = 27;

    /// <summary>IPv6 Connect 事件类型（TcpIp_TypeGroup4）。</summary>
    public const int ConnectIPv6EventType = 28;

    /// <summary>IPv6 Accept 事件类型（TcpIp_TypeGroup4）。</summary>
    public const int AcceptIPv6EventType = 31;

    /// <summary>IPv4 事件最小有效载荷长度（首部 20 字节：PID/size/daddr/saddr/dport/sport）。</summary>
    private const int Ipv4HeaderBytes = 20;

    /// <summary>IPv6 事件最小有效载荷长度（首部 44 字节：PID/size/daddr(16)/saddr(16)/dport/sport）。</summary>
    private const int Ipv6HeaderBytes = 44;

    /// <summary>判断事件类型是否属于本解码器关注的范围（避免为无关事件拷贝数据）。</summary>
    public static bool IsSupported(int eventType) => eventType switch
    {
        SendIPv4EventType or ReceiveIPv4EventType or ConnectIPv4EventType or AcceptIPv4EventType => true,
        SendIPv6EventType or ReceiveIPv6EventType or ConnectIPv6EventType or AcceptIPv6EventType => true,
        _ => false,
    };

    /// <summary>
    /// 尝试把一条 TcpIp 事件数据解码为归属事件。
    /// </summary>
    /// <param name="eventType">事件类型（<c>EVENT_TRACE_HEADER.Class.Type</c>，即 Header 的 Version 低位字节）。</param>
    /// <param name="data">事件数据字节切片（<c>MofData/MofLength</c>）。</param>
    /// <param name="timestamp">事件时间戳（已由 FILETIME 换算为 UTC；仅作诊断）。</param>
    /// <param name="evt">成功时输出的归属事件。</param>
    /// <returns>布局完整且字段有效返回 <c>true</c>；未知事件类型/长度不足/字段非法返回 <c>false</c>。</returns>
    public static bool TryDecode(int eventType, ReadOnlySpan<byte> data, DateTimeOffset timestamp, out NetworkOwnerEvent? evt)
    {
        evt = null;
        if (!IsSupported(eventType))
        {
            return false;
        }

        var isIpv6 = eventType is SendIPv6EventType or ReceiveIPv6EventType or ConnectIPv6EventType or AcceptIPv6EventType;
        var required = isIpv6 ? Ipv6HeaderBytes : Ipv4HeaderBytes;
        if (data.Length < required)
        {
            return false;
        }

        // 公共首部：PID@0、size@4；源/目的地址；dport/sport 为大端端口。
        var pid = BinaryPrimitives.ReadInt32LittleEndian(data);
        if (pid <= 0)
        {
            return false;
        }

        IPAddress daddr;
        IPAddress saddr;
        int dport;
        int sport;
        if (isIpv6)
        {
            daddr = new IPAddress(data.Slice(8, 16));
            saddr = new IPAddress(data.Slice(24, 16));
            dport = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(40, 2));
            sport = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(42, 2));
        }
        else
        {
            daddr = new IPAddress(data.Slice(8, 4));
            saddr = new IPAddress(data.Slice(12, 4));
            dport = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(16, 2));
            sport = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(18, 2));
        }

        // 端口 0 / 通配或广播地址在连接表与端点查表里无法精确匹配，直接丢弃（不猜测）。
        if (sport is <= 0 or > 65535 || dport is <= 0 or > 65535)
        {
            return false;
        }

        if (IsUnmatchable(saddr) || IsUnmatchable(daddr))
        {
            return false;
        }

        // 连接/接受事件可确定为 TCP（内核在 TCP 建连/接入路径记录带 PID 与两端）；
        // 收发类事件在 TcpIp 类别里不携带 TCP/UDP 判别位，以 Unknown 登记为“通配传输层”，查表时按包真实传输层兜底。
        var transport = eventType is ConnectIPv4EventType or AcceptIPv4EventType or ConnectIPv6EventType or AcceptIPv6EventType
            ? ProtocolId.Tcp
            : ProtocolId.Unknown;

        evt = new NetworkOwnerEvent(
            transport,
            LocalAddress: saddr,
            LocalPort: sport,
            RemoteAddress: daddr,
            RemotePort: dport,
            pid,
            timestamp);
        return true;
    }

    private static bool IsUnmatchable(IPAddress address) =>
        address.Equals(IPAddress.Any) ||
        address.Equals(IPAddress.IPv6Any) ||
        address.Equals(IPAddress.Broadcast) ||
        address.Equals(IPAddress.None) ||
        address.Equals(IPAddress.IPv6None);
}
