namespace NetLens.Kernel.Boundary;

/// <summary>边界指标（诊断/UI；主文档 §3.7.1）。</summary>
/// <param name="CallsTotal">累计调用数。</param>
/// <param name="CallsFailed">失败调用数。</param>
/// <param name="BytesIn">入向字节数。</param>
/// <param name="BytesOut">出向字节数。</param>
/// <param name="QueueDepth">当前队列深度。</param>
/// <param name="InFlight">在途请求数。</param>
/// <param name="P95RttMs">往返时延 P95（毫秒）。</param>
/// <param name="DroppedFrames">丢弃帧数。</param>
/// <param name="BackpressureEvents">背压事件数。</param>
public sealed record BoundaryMetrics(
    long CallsTotal,
    long CallsFailed,
    long BytesIn,
    long BytesOut,
    int QueueDepth,
    int InFlight,
    double P95RttMs,
    long DroppedFrames,
    long BackpressureEvents);
