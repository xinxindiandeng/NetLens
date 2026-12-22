namespace NetLens.Kernel.Boundary;

/// <summary>Worker/Helper 资源上限（主文档 §3.7.1）。</summary>
/// <param name="MaxMemoryMB">最大内存（MB）。</param>
/// <param name="MaxCpuPercent">最大 CPU 占比（百分比）。</param>
/// <param name="MaxConcurrentCalls">最大并发调用数。</param>
/// <param name="QueueCapacity">调用队列容量。</param>
/// <param name="CallTimeout">单次调用超时。</param>
/// <param name="StartupTimeout">启动超时。</param>
public sealed record WorkerLimits(
    int MaxMemoryMB,
    int MaxCpuPercent,
    int MaxConcurrentCalls,
    int QueueCapacity,
    TimeSpan CallTimeout,
    TimeSpan StartupTimeout);
