namespace NetLens.Kernel.Boundary;

/// <summary>重启/熔断策略（主文档 §3.7.1）。</summary>
public sealed record RestartPolicy
{
    /// <summary>最大重启次数（默认 3）。</summary>
    public int MaxRestarts { get; init; } = 3;

    /// <summary>基础退避（默认 1 秒）。</summary>
    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>最大退避（默认 30 秒）。</summary>
    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>熔断时长（默认 60 秒）。</summary>
    public TimeSpan CircuitOpen { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>崩溃时是否自动重启（默认是）。</summary>
    public bool RestartOnCrash { get; init; } = true;
}
