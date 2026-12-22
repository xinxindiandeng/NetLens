namespace NetLens.Kernel.Scheduling;

/// <summary>外部进程调度：槽位上限/优先级/限制/退避重启/退出清理（主文档 §3.6.1 / §16.5）。</summary>
public interface IProcessSupervisor
{
    /// <summary>启动一个受管子进程（槽位已满时按策略等待或拒绝）。</summary>
    /// <param name="spec">启动规格。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<IProcessHandle> StartAsync(ProcessSpec spec, CancellationToken ct);

    /// <summary>获取各槽位快照。</summary>
    IReadOnlyList<ProcessSlotSnapshot> Snapshot();

    /// <summary>关闭全部受管子进程。</summary>
    /// <param name="grace">宽限时间。</param>
    /// <param name="ct">取消令牌。</param>
    Task ShutdownAllAsync(TimeSpan grace, CancellationToken ct);
}
