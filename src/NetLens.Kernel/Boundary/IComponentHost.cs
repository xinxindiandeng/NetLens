namespace NetLens.Kernel.Boundary;

/// <summary>Worker/Helper 生命周期管理（<c>WorkerHostSupervisor</c> 实现，复用 <c>IProcessSupervisor</c>；主文档 §3.7.1）。</summary>
public interface IComponentHost
{
    /// <summary>组件 ID。</summary>
    string ComponentId { get; }

    /// <summary>当前生命周期状态。</summary>
    ComponentState State { get; }

    /// <summary>确保组件已启动。</summary>
    /// <param name="ct">取消令牌。</param>
    ValueTask EnsureStartedAsync(CancellationToken ct);

    /// <summary>健康探测。</summary>
    /// <param name="ct">取消令牌。</param>
    ValueTask<ComponentHealth> ProbeAsync(CancellationToken ct);

    /// <summary>重启组件。</summary>
    /// <param name="ct">取消令牌。</param>
    ValueTask RestartAsync(CancellationToken ct);

    /// <summary>停止组件。</summary>
    /// <param name="ct">取消令牌。</param>
    ValueTask StopAsync(CancellationToken ct);

    /// <summary>状态变化事件。</summary>
    event Action<ComponentState>? StateChanged;
}
