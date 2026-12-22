namespace NetLens.Kernel.Models;

/// <summary>热插拔请求（主文档 §3.8.1）。</summary>
/// <param name="ComponentId">组件 ID。</param>
/// <param name="TargetVersion">目标版本（可空）。</param>
/// <param name="StagingPath">暂存路径（可空）。</param>
/// <param name="ModeOverride">覆盖模式（可空）。</param>
/// <param name="Force">是否强制（忽略部分可解除的阻塞）。</param>
/// <param name="DrainTimeout">排空超时（可空）。</param>
/// <param name="Options">附加选项（可空）。</param>
public sealed record HotSwapRequest(
    string ComponentId,
    string? TargetVersion = null,
    string? StagingPath = null,
    HotSwapMode? ModeOverride = null,
    bool Force = false,
    TimeSpan? DrainTimeout = null,
    IReadOnlyDictionary<string, string>? Options = null);
