namespace NetLens.Application.Dto;

/// <summary>发送方案 DTO（不含解析后的目标地址；Host 为 IP 或域名）。</summary>
/// <param name="Id">方案标识（空表示新建）。</param>
/// <param name="Name">方案名称。</param>
/// <param name="Transport">传输（Tcp / Udp）。</param>
/// <param name="Host">目标主机。</param>
/// <param name="Port">目标端口。</param>
/// <param name="PayloadHex">载荷 Hex。</param>
/// <param name="RepeatCount">发送次数。</param>
/// <param name="IntervalMs">发送间隔（毫秒）。</param>
public sealed record SenderSchemeDto(
    string Id,
    string Name,
    string Transport,
    string Host,
    int Port,
    string PayloadHex,
    int RepeatCount = 1,
    int IntervalMs = 0);

/// <summary>发送结果 DTO（TCP / UDP 发送回执摘要）。</summary>
/// <param name="SentCount">成功次数。</param>
/// <param name="FailedCount">失败次数。</param>
/// <param name="BytesSent">已发送字节数。</param>
/// <param name="ElapsedMs">耗时（毫秒）。</param>
/// <param name="StoppedOnError">是否因失败提前停止。</param>
/// <param name="Error">最后一次失败原因（可空）。</param>
public sealed record SendResultDto(
    int SentCount,
    int FailedCount,
    long BytesSent,
    double ElapsedMs,
    bool StoppedOnError,
    string? Error = null);

/// <summary>差异块 DTO（左右起始行与行数，0 起）。</summary>
/// <param name="Kind">块类型（equal / change）。</param>
/// <param name="LeftStart">左侧起始行。</param>
/// <param name="LeftCount">左侧行数。</param>
/// <param name="RightStart">右侧起始行。</param>
/// <param name="RightCount">右侧行数。</param>
public sealed record DiffBlockDto(
    string Kind,
    int LeftStart,
    int LeftCount,
    int RightStart,
    int RightCount);

/// <summary>封包比对分页结果 DTO。</summary>
/// <param name="Identical">两侧是否完全一致。</param>
/// <param name="Added">右侧新增行数。</param>
/// <param name="Removed">左侧删除行数。</param>
/// <param name="PageIndex">当前页号（0 起）。</param>
/// <param name="PageCount">总页数。</param>
/// <param name="TotalBlocks">差异块总数。</param>
/// <param name="Blocks">当前页差异块。</param>
public sealed record PacketCompareDto(
    bool Identical,
    int Added,
    int Removed,
    int PageIndex,
    int PageCount,
    int TotalBlocks,
    IReadOnlyList<DiffBlockDto> Blocks);
