namespace NetLens.Kernel.Models;

/// <summary>捕获到的 SDP 摘要（不保存整段原文，仅会话/媒体元数据；主文档 §3.6.4）。</summary>
/// <param name="CallId">Call-ID（可空）。</param>
/// <param name="SessionId">会话 ID（可空）。</param>
/// <param name="MediaLines">媒体行摘要。</param>
/// <param name="IceUfrags">ICE ufrag 列表。</param>
/// <param name="Fingerprints">DTLS 指纹列表。</param>
/// <param name="ExchangeId">关联事务 ID（可空）。</param>
public sealed record SdpSnapshot(
    string? CallId,
    string? SessionId,
    IReadOnlyList<string> MediaLines,
    IReadOnlyList<string> IceUfrags,
    IReadOnlyList<string> Fingerprints,
    long? ExchangeId = null);
