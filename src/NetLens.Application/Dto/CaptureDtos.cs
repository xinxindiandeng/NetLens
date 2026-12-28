namespace NetLens.Application.Dto;

using NetLens.Kernel.Models;

/// <summary>网络接口 DTO（序号由列表顺序决定，不在 DTO 内固化）。</summary>
public sealed record NetworkInterfaceDto(
    string Id,
    string Name,
    string? Description,
    bool IsLoopback,
    bool IsUp,
    IReadOnlyList<string> Addresses,
    bool IsPrimary = false);

/// <summary>网络接口列表 DTO：附带抓包驱动可用性与不可用原因。</summary>
public sealed record NetworkInterfaceListDto(
    IReadOnlyList<NetworkInterfaceDto> Items,
    bool Available,
    string? UnavailableReason);

/// <summary>运行中应用 DTO（序号由列表顺序决定，不在 DTO 内固化；供 <c>netlens apps</c> 与 <c>capture --app</c> 选择）。</summary>
/// <param name="Pid">进程 ID。</param>
/// <param name="Name">可执行文件名。</param>
/// <param name="Path">完整路径（无权限或系统伪进程为 <c>null</c>）。</param>
public sealed record RunningAppDto(int Pid, string Name, string? Path);

/// <summary>运行中应用列表 DTO：附带进程枚举能力可用性与不可用原因。</summary>
public sealed record RunningAppListDto(
    IReadOnlyList<RunningAppDto> Items,
    bool Available,
    string? UnavailableReason);

/// <summary>随抓包启动的本地代理配置（映射到 <c>ProxyOptions</c>）。</summary>
/// <param name="Port">监听端口（1–65535）。</param>
/// <param name="ListenAddress">监听地址（空表示 127.0.0.1）。</param>
/// <param name="BypassHosts">直连主机模式（可空）。</param>
/// <param name="EnableHttpsInterception">是否启用 HTTPS 解密（MITM；未接入证书颁发机构时降级为透传并由状态警告说明）。</param>
/// <param name="Socks5Username">SOCKS5 认证用户名（空表示不要求认证）。</param>
/// <param name="Socks5Password">SOCKS5 认证密码（用户名非空时必填）。</param>
/// <param name="UpstreamProxy">上游代理（socks5:// 或 http://[user:pass@]host:port，空表示直连）。</param>
public sealed record ProxyOptionsDto(
    int Port = 8888,
    string? ListenAddress = null,
    IReadOnlyList<string>? BypassHosts = null,
    bool EnableHttpsInterception = true,
    string? Socks5Username = null,
    string? Socks5Password = null,
    string? UpstreamProxy = null);

/// <summary>代理明文落库摘要 DTO（代理会话收尾后的只读投影）。</summary>
/// <param name="SessionId">代理会话 ID。</param>
/// <param name="Connections">观测到的连接数（HTTP 转发 + HTTPS 解密）。</param>
/// <param name="DecryptedConnections">经 MITM 解密的连接数。</param>
/// <param name="Packets">落库的合成帧数。</param>
/// <param name="Bytes">落库字节数。</param>
/// <param name="Exchanges">从代理会话重组出的 HTTP 事务数（含 HTTP/1.1 与 HTTP/2）。</param>
/// <param name="Http2Connections">经 ALPN 协商为 HTTP/2 的 MITM 连接数。</param>
/// <param name="Http2Exchanges">MITM 内实时解析出的 HTTP/2 事务数。</param>
/// <param name="WebSocketMessages">经 <c>IExchangeSink.SubmitWebSocketMessagesAsync</c> 提交的 WebSocket 消息数。</param>
public sealed record ProxyRecordingDto(
    long SessionId,
    int Connections,
    int DecryptedConnections,
    long Packets,
    long Bytes,
    long Exchanges,
    int Http2Connections = 0,
    long Http2Exchanges = 0,
    long WebSocketMessages = 0);

/// <summary>代理状态 DTO（随抓包结果的只读投影）。</summary>
/// <param name="ListenAddress">监听地址。</param>
/// <param name="Port">监听端口。</param>
/// <param name="Running">是否监听中（取启动时快照）。</param>
/// <param name="Warning">能力降级说明（如 HTTPS 未解密）。</param>
/// <param name="Recording">明文落库摘要（停止后回填；未接入记录器为 <c>null</c>）。</param>
public sealed record ProxyStatusDto(
    string ListenAddress,
    int Port,
    bool Running,
    string? Warning,
    ProxyRecordingDto? Recording = null);

/// <summary>根 CA 与信任状态 DTO（不含私钥材料）。</summary>
/// <param name="Trusted">根证书是否已被系统信任库信任。</param>
/// <param name="Subject">根证书主题。</param>
/// <param name="Thumbprint">根证书 SHA-1 指纹。</param>
/// <param name="NotBefore">生效时间。</param>
/// <param name="NotAfter">过期时间。</param>
/// <param name="Warning">安装或信任降级说明。</param>
/// <param name="ExportPath">根证书 PEM 导出路径（未导出为 <c>null</c>）。</param>
public sealed record CertificateStatusDto(
    bool Trusted,
    string? Subject,
    string? Thumbprint,
    DateTimeOffset? NotBefore,
    DateTimeOffset? NotAfter,
    string? Warning,
    string? ExportPath = null);

/// <summary>启动一次控制台实时抓包的请求（全部为可选项，由应用层做默认与校验）。</summary>
/// <param name="Interface">接口选择器：序号 / 名称 / 设备 ID；空或 <c>auto</c> 取首选接口。</param>
/// <param name="SessionName">会话名称；空则自动生成。</param>
/// <param name="BpfFilter">BPF 过滤表达式（可空）。</param>
/// <param name="SnapLen">每包最大捕获字节数（68–262144）。</param>
/// <param name="Promiscuous">是否开启混杂模式。</param>
/// <param name="Duration">最长抓包时长（空表示由 Ctrl+C 停止）。</param>
/// <param name="MaxPackets">最大包数（空表示不限）。</param>
/// <param name="OutputFile">抓包结束后导出的 pcapng 路径（空则不导出）。</param>
/// <param name="Apps">应用选择器列表（<c>--app</c>，可多个）；非空表示启用按应用定向抓包（Npcap + 系统连接表用户态过滤）。</param>
/// <param name="IncludeChildren">是否包含所选应用的子进程树（仅与 <paramref name="Apps"/> 一起生效）。</param>
/// <param name="Proxy">代理配置（非空表示随抓包启动本地代理，抓包结束时自动停止）。</param>
/// <param name="EnableSystemProxy">是否把系统代理指向本次代理端口（仅与 <paramref name="Proxy"/> 一起生效，结束时自动还原）。</param>
/// <param name="ExcludeApps">排除应用选择器列表（<c>--exclude-app</c>，可多个；仅与 <paramref name="Apps"/> 一起生效，排除优先）。</param>
/// <param name="AppIds">应用身份（AppId）目标列表（v3.56 启动前多选：含未来新实例；与 <paramref name="Apps"/> 合并，任一非空即按应用抓包）。</param>
/// <param name="ExcludeAppIds">按应用身份的排除列表（v3.56，仅与按应用抓包一起生效，排除优先）。</param>
/// <param name="Interfaces">多网卡选择器列表（F199 启动入口：重复 <c>--iface</c>；非空且去重后多于一个时走多源归并，<paramref name="Interface"/> 忽略）。</param>
/// <param name="BpfFilters">
/// 逐网卡 BPF（F199 逐卡参数：重复 <c>--bpf</c>），与 <paramref name="Interfaces"/> / <paramref name="Interface"/> 的**选择器顺序**一一对应；
/// 非空时数量须与选择器数量一致，空项回落到 <paramref name="BpfFilter"/>。
/// </param>
public sealed record StartCaptureRequestDto(
    string? Interface = null,
    string? SessionName = null,
    string? BpfFilter = null,
    int SnapLen = 262144,
    bool Promiscuous = true,
    TimeSpan? Duration = null,
    long? MaxPackets = null,
    string? OutputFile = null,
    IReadOnlyList<string>? Apps = null,
    bool IncludeChildren = false,
    ProxyOptionsDto? Proxy = null,
    bool EnableSystemProxy = false,
    IReadOnlyList<string>? ExcludeApps = null,
    IReadOnlyList<string>? AppIds = null,
    IReadOnlyList<string>? ExcludeAppIds = null,
    IReadOnlyList<string>? Interfaces = null,
    IReadOnlyList<string?>? BpfFilters = null);

/// <summary>实时抓包结果 DTO。</summary>
/// <param name="SessionId">会话 ID。</param>
/// <param name="Name">会话名称。</param>
/// <param name="Mode">抓包模式。</param>
/// <param name="SourceKind">抓包源类型。</param>
/// <param name="InterfaceName">网卡名称。</param>
/// <param name="PacketCount">入库包数。</param>
/// <param name="ByteCount">入库字节数。</param>
/// <param name="ElapsedSeconds">抓包耗时（秒）。</param>
/// <param name="OutputFile">导出文件路径（未导出为 <c>null</c>）。</param>
/// <param name="ExportedBytes">导出字节数（未导出为 0）。</param>
/// <param name="Proxy">本次随抓包启动的代理状态（未启用代理时为 <c>null</c>）。</param>
public sealed record CaptureResultDto(
    long SessionId,
    string Name,
    CaptureMode Mode,
    CaptureSourceKind SourceKind,
    string InterfaceName,
    long PacketCount,
    long ByteCount,
    double ElapsedSeconds,
    string? OutputFile,
    long ExportedBytes,
    ProxyStatusDto? Proxy = null);
