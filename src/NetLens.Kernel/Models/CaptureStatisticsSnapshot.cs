namespace NetLens.Kernel.Models;

/// <summary>抓包源实时计数快照。</summary>
public sealed record CaptureStatisticsSnapshot(
    long PacketsCaptured = 0,
    long PacketsDropped = 0,
    long BytesCaptured = 0,
    long KernelDropped = 0);
