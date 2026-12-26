namespace NetLens.Kernel.Models;

/// <summary>隧道传输层种类（M10）。</summary>
public enum TunnelTransport
{
    /// <summary>QUIC（目标实现，当前未接通）。</summary>
    Quic,

    /// <summary>TLS 长连接。</summary>
    Tls,

    /// <summary>WebSocket。</summary>
    WebSocket,
}

/// <summary>隧道帧类型（<c>[Type:u8][Flags:u8][Len:u32][Payload]</c>）。</summary>
public enum TunnelMessageType : byte
{
    /// <summary>客户端问候。</summary>
    ClientHello = 1,

    /// <summary>服务端问候。</summary>
    ServerHello = 2,

    /// <summary>IP 包批次。</summary>
    IpPacketBatch = 3,

    /// <summary>心跳。</summary>
    KeepAlive = 4,

    /// <summary>心跳确认。</summary>
    KeepAliveAck = 5,

    /// <summary>策略更新。</summary>
    PolicyUpdate = 6,

    /// <summary>统计上报。</summary>
    StatsReport = 7,

    /// <summary>错误。</summary>
    Error = 8,

    /// <summary>关闭。</summary>
    Close = 9,

    /// <summary>会话恢复。</summary>
    SessionResume = 10,

    /// <summary>批次确认。</summary>
    Ack = 11,
}

/// <summary>隧道帧（已解码）。</summary>
public sealed record TunnelMessage(
    TunnelMessageType Type,
    byte[] Payload,
    byte Flags = 0,
    int Count = 0);

/// <summary>客户端问候：设备标识、令牌、平台、应用版本、型号、MTU 与能力。</summary>
public sealed record TunnelClientHello(
    string DeviceId,
    string Token,
    string Platform,
    string AppVersion,
    string Model,
    int RequestedMtu,
    IReadOnlyList<string>? Capabilities = null);

/// <summary>服务端问候：分配地址、网关、DNS、MTU 与服务端信息。</summary>
public sealed record TunnelServerHello(
    Guid SessionId,
    string AssignedAddress,
    string Gateway,
    IReadOnlyList<string> DnsServers,
    int Mtu,
    string DesktopId,
    DateTimeOffset ServerTime);

/// <summary>IP 包批次。</summary>
public sealed record TunnelIpPacketBatch(IReadOnlyList<byte[]> Packets);

/// <summary>策略更新（拦截主机、绕过主机、是否 MITM、排除路由）。</summary>
public sealed record TunnelPolicyUpdate(
    IReadOnlyList<string>? InterceptHosts = null,
    IReadOnlyList<string>? BypassHosts = null,
    bool EnableMitm = true,
    IReadOnlyList<string>? ExcludedRoutes = null);

/// <summary>隧道错误。</summary>
public sealed record TunnelError(ushort Code, string Message, bool Fatal = false);

/// <summary>已连接的隧道会话摘要。</summary>
public sealed record TunnelSession(
    Guid ConnectionId,
    string DeviceId,
    TunnelTransport Transport,
    string AssignedAddress,
    DateTimeOffset ConnectedAt);

/// <summary>隧道网关选项（IP 池、网关、DNS、MTU 与接入标记）。</summary>
public sealed record TunnelGatewayOptions(
    string PoolStart = "10.66.0.2",
    string Gateway = "10.66.0.1",
    IReadOnlyList<string>? DnsServers = null,
    int Mtu = 1400,
    string SourceTag = "mobile-vpn");

/// <summary>隧道服务端契约：监听、会话列表与启停（M10）。</summary>
public interface ITunnelServer : IAsyncDisposable
{
    /// <summary>是否正在监听。</summary>
    bool IsRunning { get; }

    /// <summary>当前会话快照。</summary>
    IReadOnlyList<TunnelSession> Sessions { get; }

    /// <summary>启动监听。</summary>
    Task StartAsync(CancellationToken ct = default);

    /// <summary>停止监听并关闭会话。</summary>
    Task StopAsync(CancellationToken ct = default);
}

/// <summary>移动网关服务端选项（M10）：监听端口、传输、设备上限、虚拟网段与开关。</summary>
public sealed record TunnelServerOptions(
    int Port = 8443,
    TunnelTransport Transport = TunnelTransport.Quic,
    int MaxDevices = 16,
    int DefaultMtu = 1400,
    string TunnelNetworkCidr = "10.66.0.0/24",
    bool EnableGatewayForwarding = true,
    bool EnableMitmRedirect = true,
    bool AllowLanClients = true);

/// <summary>移动网关启动结果：运行状态、端口、传输与说明。</summary>
public sealed record TunnelServerInfo(
    bool Running,
    int Port,
    TunnelTransport Transport,
    int MaxDevices,
    string TunnelNetworkCidr,
    string? Note = null);

/// <summary>已连接的隧道设备（会话 ID、设备标识、虚拟地址与最近下发的策略快照）。</summary>
public sealed record ConnectedDevice(
    Guid ConnectionId,
    string DeviceId,
    TunnelTransport Transport,
    string AssignedAddress,
    DateTimeOffset ConnectedAt,
    TunnelPolicyUpdate? Policy = null);
