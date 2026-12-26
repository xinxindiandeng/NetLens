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
