namespace NetLens.Kernel.Models;

/// <summary>远程包传输记录（M12）：单包原始帧 + 链路类型 + 接口 + 时间戳。</summary>
public sealed record RemotePacketRecord(
    byte[] Data,
    int LinkType = 1,
    int InterfaceIndex = 0,
    long TimestampUnixNanos = 0,
    int OriginalLength = 0,
    PacketDirection Direction = PacketDirection.Unknown);

/// <summary>远程 Agent 握手信息。</summary>
public sealed record AgentHello(
    string AgentId,
    string Version,
    IReadOnlyList<string> Interfaces,
    string Platform);

/// <summary>远程 Agent 源选项。</summary>
public sealed record RemoteAgentOptions(
    string Host,
    int Port = 8443,
    string Token = "",
    TunnelTransport Transport = TunnelTransport.Quic,
    string? ServerCertFingerprint = null,
    IReadOnlyList<string>? Interfaces = null,
    string? BpfFilter = null,
    int BatchSize = 64);

/// <summary>SSH 执行远端 tshark 的选项。</summary>
public sealed record SshTSharkOptions(
    string Host,
    int Port = 22,
    string User = "",
    string? AuthDescription = null,
    string RemoteInterface = "any",
    string? BpfFilter = null,
    string TSharkPath = "tshark",
    TimeSpan? ConnectTimeout = null);

/// <summary>rpcapd 远程抓包选项。</summary>
public sealed record RpcapOptions(
    string Host,
    int Port = 2002,
    string? User = null,
    string? InterfaceName = null,
    TimeSpan? Timeout = null);

/// <summary>远程源工厂契约（M12）：Agent / SSH tshark / rpcap。</summary>
public interface IRemoteSourceFactory
{
    /// <summary>创建远程 Agent 抓包源。</summary>
    Contracts.ICaptureSource CreateAgent(RemoteAgentOptions options);

    /// <summary>创建 SSH tshark 抓包源。</summary>
    Contracts.ICaptureSource CreateSsh(SshTSharkOptions options);

    /// <summary>创建 rpcap 抓包源。</summary>
    Contracts.ICaptureSource CreateRpcap(RpcapOptions options);
}

/// <summary>远程抓包源类型（M12）。</summary>
public enum RemoteSourceKind
{
    /// <summary>远程 Agent（QUIC / TLS / WebSocket 隧道）。</summary>
    Agent,

    /// <summary>SSH 执行远端 tshark。</summary>
    SshTShark,

    /// <summary>rpcapd 远程抓包。</summary>
    Rpcap,
}

/// <summary>远程源创建请求：统一入参，按类型组装对应源选项（端口为 null 时用该类型默认端口）。</summary>
public sealed record RemoteSourceRequest(
    RemoteSourceKind Kind,
    string Host,
    int? Port = null,
    string? Token = null,
    string? User = null,
    string? RemoteInterface = null,
    string? BpfFilter = null,
    string? ServerCertFingerprint = null,
    TunnelTransport Transport = TunnelTransport.Quic);

/// <summary>远程 Agent 服务端选项（M12）：监听端口、传输、连接上限与令牌校验。</summary>
public sealed record AgentServerOptions(
    int Port = 8443,
    TunnelTransport Transport = TunnelTransport.Quic,
    int MaxAgents = 8,
    bool RequireToken = true,
    string? Token = null);

/// <summary>远程 Agent 服务端启动结果：运行状态、端口、传输、连接上限与说明。</summary>
public sealed record AgentServerInfo(
    bool Running,
    int Port,
    TunnelTransport Transport,
    int MaxAgents,
    string? Note = null);

/// <summary>已连接的远程 Agent（连接 ID、Agent 标识、版本、平台与连接时间）。</summary>
public sealed record ConnectedAgent(
    Guid ConnectionId,
    string AgentId,
    string Version,
    string Platform,
    DateTimeOffset ConnectedAt);
