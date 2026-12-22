namespace NetLens.Kernel.Scheduling;

/// <summary>调度组合配置（组合根注册；主文档 §3.6.1 / §16.6 默认值）。</summary>
public sealed record SchedulerOptions
{
    /// <summary>内存预算（MB；0 表示自动按物理内存比例）。</summary>
    public int MemoryBudgetMB { get; init; }

    /// <summary>同时初始化模块的最大数（默认 2）。</summary>
    public int MaxParallelModuleInit { get; init; } = 2;

    /// <summary>单个模块初始化超时（默认 5 秒）。</summary>
    public TimeSpan ModuleInitTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>模块空闲温卸载阈值（默认 60 秒）。</summary>
    public TimeSpan WarmUnloadIdle { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>关闭宽限时间（默认 5 秒）。</summary>
    public TimeSpan ShutdownGrace { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>管线分片数（0 表示按核数）。</summary>
    public int PipelineShards { get; init; }

    /// <summary>交互通道并发数（0 表示使用策略默认值）。</summary>
    public int InteractiveConcurrency { get; init; }

    /// <summary>批处理通道并发数（0 表示使用策略默认值）。</summary>
    public int BatchConcurrency { get; init; }

    /// <summary>后台通道并发数（0 表示使用策略默认值）。</summary>
    public int BackgroundConcurrency { get; init; }

    /// <summary>子进程调用超时（默认 5 秒）。</summary>
    public TimeSpan ProcessCallTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>是否启用 Server GC（仅启动前配置生效；默认否）。</summary>
    public bool EnableServerGc { get; init; }
}
