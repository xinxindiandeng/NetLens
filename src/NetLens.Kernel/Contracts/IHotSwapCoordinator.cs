namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>热插拔统一协调（预检/切换/快照/回滚；主文档 §3.8.2）。</summary>
public interface IHotSwapCoordinator
{
    /// <summary>预检热插拔请求。</summary>
    /// <param name="request">热插拔请求。</param>
    /// <param name="ct">取消令牌。</param>
    Task<HotSwapPreflight> PreflightAsync(HotSwapRequest request, CancellationToken ct);

    /// <summary>执行热插拔。</summary>
    /// <param name="request">热插拔请求。</param>
    /// <param name="progress">进度回调（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    Task<HotSwapResult> SwapAsync(HotSwapRequest request, IProgress<HotSwapProgress>? progress, CancellationToken ct);

    /// <summary>回滚指定组件的上一次热插拔。</summary>
    /// <param name="componentId">组件 ID。</param>
    /// <param name="ct">取消令牌。</param>
    Task<bool> RollbackAsync(string componentId, CancellationToken ct);

    /// <summary>获取可热插拔组件运行态快照。</summary>
    IReadOnlyList<ComponentRuntimeInfo> Snapshot();
}
