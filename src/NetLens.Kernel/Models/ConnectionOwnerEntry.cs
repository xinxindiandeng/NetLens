namespace NetLens.Kernel.Models;

using System.Net;

/// <summary>系统连接表条目：本地端点 → 持有该端点的进程 PID（TCP/UDP，IPv4/IPv6）。</summary>
/// <param name="Transport">传输协议（<see cref="ProtocolId.Tcp"/> 或 <see cref="ProtocolId.Udp"/>）。</param>
/// <param name="LocalAddress">本地地址（监听/未连接套接字为 <see cref="IPAddress.Any"/> 或 <see cref="IPAddress.IPv6Any"/>）。</param>
/// <param name="LocalPort">本地端口（主机字节序）。</param>
/// <param name="RemoteAddress">远端地址（无连接/监听为通配地址）。</param>
/// <param name="RemotePort">远端端口（无连接/监听为 0）。</param>
/// <param name="Pid">持有进程 PID。</param>
public sealed record ConnectionOwnerEntry(
    ProtocolId Transport,
    IPAddress LocalAddress,
    int LocalPort,
    IPAddress RemoteAddress,
    int RemotePort,
    int Pid);
