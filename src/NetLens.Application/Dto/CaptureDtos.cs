namespace NetLens.Application.Dto;

using NetLens.Kernel.Models;

/// <summary>网络接口 DTO（序号由列表顺序决定，不在 DTO 内固化）。</summary>
public sealed record NetworkInterfaceDto(
    string Id,
    string Name,
    string? Description,
    bool IsLoopback,
    bool IsUp,
    IReadOnlyList<string> Addresses);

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
    bool IncludeChildren = false);

/// <summary>实时抓包结果 DTO。</summary>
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
    long ExportedBytes);
