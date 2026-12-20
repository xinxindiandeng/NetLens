namespace NetLens.Kernel.Models;

/// <summary>会话统计快照（服务/UI 只读）。</summary>
public sealed record CaptureStatistics(
    long PacketsCaptured = 0,
    long PacketsDropped = 0,
    long BytesCaptured = 0,
    long FlowsSeen = 0,
    long ExchangesSeen = 0,
    long KernelDropped = 0,
    long PipelineDropped = 0,
    long DissectionErrors = 0,
    double PacketsPerSecond = 0,
    double BytesPerSecond = 0,
    long StorageBytes = 0);
