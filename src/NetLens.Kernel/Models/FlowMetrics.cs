namespace NetLens.Kernel.Models;

/// <summary>流指标（最小集）。</summary>
public sealed record FlowMetrics(
    double DurationMs = 0,
    int Retransmissions = 0,
    int DuplicateAcks = 0,
    int OutOfOrder = 0,
    int ZeroWindow = 0,
    int Resets = 0,
    double? RttMs = null,
    double ThroughputBps = 0,
    int MaxSegmentSize = 0);
