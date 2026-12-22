namespace NetLens.Modules.Rules;

/// <summary>断点管理器设置。</summary>
public sealed record BreakpointSettings
{
    /// <summary>默认自动放行超时（默认 5 分钟）。</summary>
    public TimeSpan AutoResume { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>最大同时等待的断点数（默认 32）。</summary>
    public int MaxPaused { get; init; } = 32;
}
