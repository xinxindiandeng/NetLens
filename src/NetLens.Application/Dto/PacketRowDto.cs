namespace NetLens.Application.Dto;

using NetLens.Kernel.Models;

/// <summary>
/// 包列表行 DTO（仅摘要信息，供表格展示）。
/// 归属字段（<c>ProcessName</c> / <c>Pid</c> / <c>OwnerKey</c> / <c>ProcessPath</c>）来自随包落库的进程归属：
/// 按应用抓包与网卡抓包（连接表归属）均会填充；无归属证据时为 <c>null</c>。<c>OwnerKey</c> 取 <c>exact</c> / <c>high</c> / <c>inferred</c> / <c>unknown</c>。
/// HTTP 摘要字段（<c>HttpMethod</c> / <c>HttpHost</c> / <c>HttpPath</c> / <c>HttpStatus</c>）来自 HTTP/1.x 文本报文与 HTTP/2 可解头部：
/// 请求包填方法与主机/路径，响应包填状态码；非 HTTP 或未解析时为 <c>null</c>（界面显示「—」）。
/// 末尾列表摘要字段来自单包解析树（<c>PacketRowSummary</c>）：TLS SNI、DNS 查询名、端点地址 / 端口与信息列文本（最具体协议节点摘要）；
/// 无解析结果时为 <c>null</c>，界面按协议语义回退显示。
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
    int? HttpStatus = null,
    string? ServerName = null,
    string? DnsQuery = null,
    string? InfoText = null,
    string? SrcIp = null,
    string? DstIp = null,
    int? SrcPort = null,
    int? DstPort = null,
    string? ProcessPath = null);
