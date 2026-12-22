namespace NetLens.Kernel.Models;

/// <summary>一条媒体轨道（主文档 §3.6.4）。</summary>
/// <param name="Ssrc">同步源标识。</param>
/// <param name="Kind">媒体类型。</param>
/// <param name="Codec">编解码器名（可空）。</param>
/// <param name="PayloadType">载荷类型（可空）。</param>
/// <param name="ClockRate">时钟频率（可空）。</param>
/// <param name="Channels">声道数（可空）。</param>
/// <param name="TrackId">轨道 ID（可空）。</param>
/// <param name="Mid">媒体标识（MID，可空）。</param>
/// <param name="Direction">传输方向（可空）。</param>
public sealed record MediaTrack(
    uint Ssrc,
    MediaKind Kind,
    string? Codec = null,
    int? PayloadType = null,
    int? ClockRate = null,
    int? Channels = null,
    string? TrackId = null,
    string? Mid = null,
    string? Direction = null);
