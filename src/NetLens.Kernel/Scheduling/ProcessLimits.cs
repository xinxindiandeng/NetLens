namespace NetLens.Kernel.Scheduling;

/// <summary>子进程资源限制（平台适配尽力执行；主文档 §3.6.1）。</summary>
public sealed record ProcessLimits
{
    /// <summary>最大内存（MB；空表示不限）。</summary>
    public int? MaxMemoryMB { get; init; }

    /// <summary>最大 CPU 时间（秒；空表示不限）。</summary>
    public int? MaxCpuSeconds { get; init; }

    /// <summary>进程优先级（空表示默认 BelowNormal）。</summary>
    public System.Diagnostics.ProcessPriorityClass? Priority { get; init; }

    /// <summary>每秒最多读取的标准输出行数（默认 2000）。</summary>
    public int MaxStdoutLinesPerSecond { get; init; } = 2000;

    /// <summary>标准错误最大保留字节（默认 1 MB）。</summary>
    public int MaxStderrBytes { get; init; } = 1024 * 1024;

    /// <summary>最大重启次数（默认 3）。</summary>
    public int MaxRestarts { get; init; } = 3;

    /// <summary>重启退避基数（默认 1 秒）。</summary>
    public TimeSpan RestartBackoffBase { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>停止时是否连同进程树一起终止（默认是）。</summary>
    public bool KillTreeOnStop { get; init; } = true;
}
