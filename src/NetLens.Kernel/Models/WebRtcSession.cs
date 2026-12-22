namespace NetLens.Kernel.Models;

/// <summary>WebRTC 会话（信令 + ICE + DTLS + 媒体流聚合，跨流关联；主文档 §3.6.4）。</summary>
/// <param name="Id">会话 ID。</param>
/// <param name="CaptureSessionId">所属抓包会话 ID。</param>
/// <param name="CallId">Call-ID（可空）。</param>
/// <param name="Offer">Offer SDP 摘要（可空）。</param>
/// <param name="Answer">Answer SDP 摘要（可空）。</param>
/// <param name="Candidates">ICE 候选。</param>
/// <param name="Dtls">DTLS 信息（可空）。</param>
/// <param name="Tracks">媒体轨道。</param>
/// <param name="Streams">RTP 流统计。</param>
/// <param name="KeySource">当前密钥来源。</param>
/// <param name="SignalingExchangeId">关联信令事务 ID（可空）。</param>
/// <param name="StartedAt">开始时间。</param>
/// <param name="UpdatedAt">更新时间。</param>
/// <param name="Error">关联错误说明（可空）。</param>
public sealed record WebRtcSession(
    long Id,
    long CaptureSessionId,
    string? CallId,
    SdpSnapshot? Offer,
    SdpSnapshot? Answer,
    IReadOnlyList<IceCandidateInfo> Candidates,
    DtlsInfo? Dtls,
    IReadOnlyList<MediaTrack> Tracks,
    IReadOnlyList<RtpStreamStats> Streams,
    WebRtcKeySource KeySource,
    long? SignalingExchangeId,
    DateTimeOffset StartedAt,
    DateTimeOffset UpdatedAt,
    string? Error = null);
