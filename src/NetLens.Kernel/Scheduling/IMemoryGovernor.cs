namespace NetLens.Kernel.Scheduling;

/// <summary>统一内存额度/压力/淘汰调度（单一事实源：内存归属只在此记账；主文档 §3.6.1 / §16.3）。</summary>
public interface IMemoryGovernor
{
    /// <summary>申请内存额度；额度不足且等待超时返回 <c>null</c>。</summary>
    /// <param name="kind">租约用途。</param>
    /// <param name="account">记账账户。</param>
    /// <param name="bytes">申请字节数。</param>
    /// <param name="wait">最长等待时间（空表示不等待）。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<MemoryLease?> RentAsync(MemoryLeaseKind kind, string account, long bytes, TimeSpan? wait = null, CancellationToken ct = default);

    /// <summary>查询某用途的额度上限。</summary>
    /// <param name="kind">租约用途。</param>
    long GetLimit(MemoryLeaseKind kind);

    /// <summary>设置某用途的额度上限（仅设置页/策略重载调用）。</summary>
    /// <param name="kind">租约用途。</param>
    /// <param name="bytes">新上限（字节）。</param>
    void SetLimit(MemoryLeaseKind kind, long bytes);

    /// <summary>获取内存快照。</summary>
    MemorySnapshot Snapshot();

    /// <summary>订阅压力级别变化；释放返回值即退订。</summary>
    /// <param name="onChanged">变化回调。</param>
    IDisposable SubscribePressure(Action<MemoryPressureLevel> onChanged);

    /// <summary>登记缓存/缓冲回缩回调；压力升高或手动 Trim 时被调用。释放返回值即注销。</summary>
    /// <param name="onTrim">回缩回调（参数：用途、建议目标字节数、取消令牌）。</param>
    IDisposable SubscribeTrim(Func<MemoryLeaseKind, long, CancellationToken, ValueTask> onTrim);
}
