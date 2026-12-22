namespace NetLens.Kernel.Scheduling;

/// <summary>统一任务调度入口（禁止模块/服务直接 <c>new Thread</c> 或 <c>Task.Run</c> 长任务；主文档 §3.6.1 / §16.4）。</summary>
public interface IWorkScheduler
{
    /// <summary>按选项调度并等待一个任务完成。</summary>
    /// <param name="work">任务体（必须响应取消令牌）。</param>
    /// <param name="options">调度选项。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask RunAsync(Func<CancellationToken, ValueTask> work, ScheduleOptions options, CancellationToken ct);

    /// <summary>按选项调度并等待一个带返回值的任务完成。</summary>
    /// <typeparam name="T">返回值类型。</typeparam>
    /// <param name="work">任务体（必须响应取消令牌）。</param>
    /// <param name="options">调度选项。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<T> RunAsync<T>(Func<CancellationToken, ValueTask<T>> work, ScheduleOptions options, CancellationToken ct);

    /// <summary>获取各通道运行快照（只读）。</summary>
    IReadOnlyList<LaneSnapshot> Snapshot();

    /// <summary>等待指定通道排空至超时。</summary>
    /// <param name="lane">通道。</param>
    /// <param name="timeout">最长等待时间。</param>
    /// <param name="ct">取消令牌。</param>
    Task DrainAsync(WorkLane lane, TimeSpan timeout, CancellationToken ct);

    /// <summary>订阅周期指标采样；释放返回值即退订。</summary>
    /// <param name="onSample">采样回调。</param>
    IDisposable SubscribeMetrics(Action<SchedulerMetrics> onSample);
}
