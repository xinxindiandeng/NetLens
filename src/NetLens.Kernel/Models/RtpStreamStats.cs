namespace NetLens.Kernel.Models;

/// <summary>RTP 流质量统计（主文档 §3.6.4）。</summary>
/// <param name="Ssrc">同步源标识。</param>
/// <param name="Kind">媒体类型。</param>
/// <param name="Packets">收到包数。</param>
/// <param name="LostPackets">丢包数。</param>
/// <param name="LossRate">丢包率（0–1）。</param>
/// <param name="JitterMs">抖动（毫秒）。</param>
/// <param name="RttMs">往返时延（毫秒，可空）。</param>
/// <param name="Bytes">累计字节数。</param>
/// <param name="BitrateKbps">码率（kbps，可空）。</param>
/// <param name="MosEstimate">MOS 估算（1–4.5，仅参考，可空）。</param>
/// <param name="LastSeq">最后序号（可空）。</param>
/// <param name="FirstTimestamp">首个时间戳（可空）。</param>
/// <param name="LastTimestamp">最后时间戳（可空）。</param>
/// <param name="IsDecrypted">是否已解密。</param>
public sealed record RtpStreamStats(
    uint Ssrc,
    MediaKind Kind,
    int Packets,
    int LostPackets,
    double LossRate,
    double JitterMs,
    double? RttMs,
    long Bytes,
    double? BitrateKbps,
    double? MosEstimate,
    int? LastSeq,
    long? FirstTimestamp,
    long? LastTimestamp,
    bool IsDecrypted);
