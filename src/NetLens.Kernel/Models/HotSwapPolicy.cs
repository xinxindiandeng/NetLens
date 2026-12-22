namespace NetLens.Kernel.Models;

/// <summary>组件热插拔策略（描述符/清单声明；主文档 §3.8.1）。</summary>
public sealed record HotSwapPolicy
{
    /// <summary>热插拔能力。</summary>
    public HotSwapMode Mode { get; init; }

    /// <summary>是否要求组件空闲（默认是）。</summary>
    public bool RequireIdle { get; init; } = true;

    /// <summary>抓包期间是否允许（默认否）。</summary>
    public bool AllowDuringCapture { get; init; }

    /// <summary>有活动会话时是否允许（默认否）。</summary>
    public bool AllowDuringSession { get; init; }

    /// <summary>排空超时（默认 30 秒）。</summary>
    public TimeSpan DrainTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>稳定窗口（默认 60 秒）。</summary>
    public TimeSpan StabilityWindow { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>是否需要状态交接（默认否）。</summary>
    public bool RequiresStateHandoff { get; init; }
}
