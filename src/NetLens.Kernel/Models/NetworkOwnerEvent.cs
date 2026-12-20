namespace NetLens.Kernel.Models;

using System.Net;

/// <summary>
/// ETW 网络归属事件（主文档 §21.4.3「ETW 兜底」）：从 NT Kernel Logger 的 TcpIp 事件解码出的
/// “本地端点 → 远端端点 → 持有进程 PID”快照，用于连接表快照来不及覆盖的极端短连接归属。
/// </summary>
/// <param name="Transport">
/// 传输层协议：连接/接受类事件可确定为 <see cref="ProtocolId.Tcp"/>；
/// 收发类事件（send/recv）在 TcpIp 类事件里不区分 TCP/UDP，使用 <see cref="ProtocolId.Unknown"/> 表示“通配任一传输层”。
/// </param>
/// <param name="LocalAddress">本地地址（IPv4 或 IPv6；IPv4-mapped IPv6 已在入口归一为 IPv4）。</param>
/// <param name="LocalPort">本地端口（主机字节序，1–65535）。</param>
/// <param name="RemoteAddress">远端地址（IPv4 或 IPv6）。</param>
/// <param name="RemotePort">远端端口（主机字节序，1–65535）。</param>
/// <param name="Pid">持有该连接/套接字的进程 PID。</param>
/// <param name="Timestamp">事件发生时间（ETW 时间戳换算后的 UTC 时间；仅用于诊断与排错）。</param>
public sealed record NetworkOwnerEvent(
    ProtocolId Transport,
    IPAddress LocalAddress,
    int LocalPort,
    IPAddress RemoteAddress,
    int RemotePort,
    int Pid,
    DateTimeOffset Timestamp);
