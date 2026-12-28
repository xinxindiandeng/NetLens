namespace NetLens.Application.Dto;

using NetLens.Kernel.Models;

/// <summary>
/// 包列表行 DTO（仅摘要信息，供表格展示）。
/// 末尾三个归属字段（<c>ProcessName</c> / <c>Pid</c> / <c>OwnerKey</c>）来自随包落库的进程归属：
/// 按应用抓包时填充；无归属证据时为 <c>null</c>。<c>OwnerKey</c> 取 <c>exact</c> / <c>high</c> / <c>inferred</c> / <c>unknown</c>。
/// 末尾四个 HTTP 摘要字段（<c>HttpMethod</c> / <c>HttpHost</c> / <c>HttpPath</c> / <c>HttpStatus</c>）来自 HTTP/1.x 解析：
/// 请求包填方法与主机/路径，响应包填状态码；非 HTTP 或未解析时为 <c>null</c>（界面显示「—」）。
/// </summary>
public sealed record PacketRowDto(
    long Id,
    long Sequence,
    DateTimeOffset Timestamp,
    ProtocolId TopProtocol,
    ProtocolId AppProtocol,
    string? Flow,
    int CapturedLength,
    int OriginalLength,
    PacketDirection Direction,
    PacketVerdict Verdict,
    int ExpertCount,
    string? ProcessName = null,
    int? Pid = null,
    string? OwnerKey = null,
    string? HttpMethod = null,
    string? HttpHost = null,
    string? HttpPath = null,
    int? HttpStatus = null);
