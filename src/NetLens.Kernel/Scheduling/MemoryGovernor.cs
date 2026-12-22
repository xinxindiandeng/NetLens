namespace NetLens.Kernel.Scheduling;

using System.Diagnostics;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;

/// <summary>
/// 统一内存额度/压力调度最小实现（主文档 §3.6.1 / §16.3）：按用途限额与总预算批准租约，
/// 释放时归还；按总预算占用比例计算 <see cref="MemoryPressureLevel"/> 并通知订阅者，
/// 支持压力升高或手动 Trim 时回调缓存/缓冲回缩。内存归属只在此记账。
/// </summary>
public sealed class MemoryGovernor : IMemoryGovernor
{
    private const string Category = "NetLens.Kernel.Scheduling.MemoryGovernor";

    private static readonly MemoryLeaseKind[] AllKinds = Enum.GetValues<MemoryLeaseKind>();

    private readonly object _sync = new();
    private readonly Dictionary<MemoryLeaseKind, long> _limits = [];
    private readonly Dictionary<MemoryLeaseKind, long> _used = [];
    private readonly Dictionary<MemoryLease, long> _trackedBytes = [];
    private readonly List<Action<MemoryPressureLevel>> _pressureSubscribers = [];
    private readonly List<Func<MemoryLeaseKind, long, CancellationToken, ValueTask>> _trimCallbacks = [];
    private readonly long _totalLimit;
    private readonly ILogSink _log;
    private readonly IClock _clock;
    private long _totalUsed;
    private long _rentedLeases;
    private long _rejectedRentals;
    private long _pressureEvents;
    private MemoryPressureLevel _level = MemoryPressureLevel.Normal;

    /// <summary>创建内存治理器。</summary>
    /// <param name="options">调度配置（决定内存预算；空使用默认值）。</param>
    /// <param name="log">日志落点（可选）。</param>
    /// <param name="clock">时钟（可选）。</param>
    public MemoryGovernor(SchedulerOptions? options = null, ILogSink? log = null, IClock? clock = null)
    {
        var resolved = options ?? new SchedulerOptions();
        _totalLimit = ResolveTotalLimitBytes(resolved.MemoryBudgetMB);
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
        foreach (var kind in AllKinds)
        {
            _limits[kind] = ComputeKindLimit(kind, _totalLimit);
            _used[kind] = 0;
        }
    }

    /// <summary>累计内存压力级别变化次数。</summary>
    public long PressureEvents
    {
        get
        {
            lock (_sync)
            {
                return _pressureEvents;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask<MemoryLease?> RentAsync(MemoryLeaseKind kind, string account, long bytes, TimeSpan? wait = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        if (bytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bytes), "申请字节数不能为负。");
        }

        if (wait is { } limit && limit < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(wait), "等待时间不能为负。");
        }

        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), $"未知租约用途：{kind}。");
        }

        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            MemoryLease? granted = null;
            MemoryPressureLevel? changed = null;
            lock (_sync)
            {
                if (_totalUsed + bytes <= _totalLimit && _used[kind] + bytes <= _limits[kind])
                {
                    granted = GrantLocked(kind, account, bytes, out changed);
                }
                else if (wait is null)
                {
                    _rejectedRentals++;
                }
            }

            if (granted is not null)
            {
                if (changed is { } level)
                {
                    NotifyPressure(level);
                }

                return granted;
            }

            if (wait is null)
            {
                LogRejected(kind, account, bytes, "额度不足");
                return null;
            }

            if (Stopwatch.GetElapsedTime(started) >= wait.Value)
            {
                lock (_sync)
                {
                    _rejectedRentals++;
                }

                LogRejected(kind, account, bytes, "等待超时");
                return null;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public long GetLimit(MemoryLeaseKind kind)
    {
        lock (_sync)
        {
            return _limits.TryGetValue(kind, out var limit) ? limit : 0;
        }
    }

    /// <inheritdoc />
    public void SetLimit(MemoryLeaseKind kind, long bytes)
    {
        if (bytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bytes), "额度上限不能为负。");
        }

        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), $"未知租约用途：{kind}。");
        }

        MemoryPressureLevel? changed = null;
        lock (_sync)
        {
            _limits[kind] = bytes;
            changed = RecomputePressureLocked();
        }

        if (changed is not null)
        {
            NotifyPressure(changed.Value);
        }
    }

    /// <inheritdoc />
    public MemorySnapshot Snapshot()
    {
        lock (_sync)
        {
            return new MemorySnapshot(
                _level,
                _totalLimit,
                _totalUsed,
                new Dictionary<MemoryLeaseKind, long>(_limits),
                new Dictionary<MemoryLeaseKind, long>(_used),
                _rentedLeases,
                _rejectedRentals);
        }
    }

    /// <inheritdoc />
    public IDisposable SubscribePressure(Action<MemoryPressureLevel> onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        lock (_sync)
        {
            _pressureSubscribers.Add(onChanged);
        }

        return new Unsubscriber<Action<MemoryPressureLevel>>(onChanged, RemovePressureSubscriber);
    }

    /// <inheritdoc />
    public IDisposable SubscribeTrim(Func<MemoryLeaseKind, long, CancellationToken, ValueTask> onTrim)
    {
        ArgumentNullException.ThrowIfNull(onTrim);
        lock (_sync)
        {
            _trimCallbacks.Add(onTrim);
        }

        return new Unsubscriber<Func<MemoryLeaseKind, long, CancellationToken, ValueTask>>(onTrim, RemoveTrimCallback);
    }

    /// <summary>按当前压力级别触发一次缓存/缓冲回缩回调（手动 Trim 或 <c>RuntimeSchedulerService.RebalanceAsync</c> 调用）。</summary>
    /// <param name="level">压力级别（决定回缩目标）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<int> RequestTrimAsync(MemoryPressureLevel level, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(level))
        {
            throw new ArgumentOutOfRangeException(nameof(level), $"未知内存压力级别：{level}。");
        }

        Func<MemoryLeaseKind, long, CancellationToken, ValueTask>[] callbacks;
        lock (_sync)
        {
            callbacks = [.. _trimCallbacks];
        }

        if (callbacks.Length == 0)
        {
            return 0;
        }

        var notified = 0;
        foreach (var callback in callbacks)
        {
            foreach (var kind in AllKinds)
            {
                ct.ThrowIfCancellationRequested();
                var limit = GetLimit(kind);
                var target = level switch
                {
                    MemoryPressureLevel.Normal => limit / 2,
                    MemoryPressureLevel.Elevated => limit / 4,
                    _ => 0L,
                };
                try
                {
                    await callback(kind, target, ct).ConfigureAwait(false);
                    notified++;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.MemoryLeaseRejected, $"内存回缩回调异常：{kind} {ex.GetType().Name}", ex));
                }
            }
        }

        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.MemoryTrimRequested, $"内存回缩触发：等级 {level}，回调 {notified} 次"));
        return notified;
    }

    private static long ResolveTotalLimitBytes(int budgetMB)
    {
        if (budgetMB > 0)
        {
            return budgetMB * 1024L * 1024L;
        }

        long available;
        try
        {
            available = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        }
        catch (InvalidOperationException)
        {
            available = 0;
        }

        if (available <= 0)
        {
            return 256L * 1024L * 1024L;
        }

        var auto = available / 10;
        return Math.Clamp(auto, 128L * 1024L * 1024L, 1024L * 1024L * 1024L);
    }

    private static long ComputeKindLimit(MemoryLeaseKind kind, long total) => kind switch
    {
        MemoryLeaseKind.RingBuffer => total * 25 / 100,
        MemoryLeaseKind.PacketBatch => total * 15 / 100,
        MemoryLeaseKind.Reassembly => total * 15 / 100,
        MemoryLeaseKind.SearchIndex => total * 10 / 100,
        MemoryLeaseKind.Cache => total * 10 / 100,
        MemoryLeaseKind.AiContext => total * 5 / 100,
        MemoryLeaseKind.KnowledgeCache => total * 5 / 100,
        MemoryLeaseKind.Plugin => total * 5 / 100,
        MemoryLeaseKind.DecodeBuffer => total * 5 / 100,
        _ => total * 5 / 100,
    };

    private MemoryLease GrantLocked(MemoryLeaseKind kind, string account, long bytes, out MemoryPressureLevel? changed)
    {
        _used[kind] += bytes;
        _totalUsed += bytes;
        _rentedLeases++;
        changed = RecomputePressureLocked();
        var lease = new MemoryLease(
            kind,
            account,
            bytes,
            onResize: ResizeLease,
            onDispose: ReleaseLease);
        _trackedBytes[lease] = bytes;
        return lease;
    }

    private void ResizeLease(MemoryLease lease, long newBytes)
    {
        MemoryPressureLevel? changed = null;
        var changedBytes = false;
        lock (_sync)
        {
            if (!_trackedBytes.TryGetValue(lease, out var tracked))
            {
                return;
            }

            var delta = newBytes - tracked;
            if (delta == 0)
            {
                return;
            }

            _trackedBytes[lease] = newBytes;
            _used[lease.Kind] = Math.Max(0, _used[lease.Kind] + delta);
            _totalUsed = Math.Max(0, _totalUsed + delta);
            changed = RecomputePressureLocked();
            changedBytes = true;
        }

        if (changedBytes && changed is not null)
        {
            NotifyPressure(changed.Value);
        }
    }

    private void ReleaseLease(MemoryLease lease)
    {
        MemoryPressureLevel? changed = null;
        lock (_sync)
        {
            if (!_trackedBytes.Remove(lease, out var bytes))
            {
                return;
            }

            if (_used.TryGetValue(lease.Kind, out var used))
            {
                _used[lease.Kind] = Math.Max(0, used - bytes);
            }

            _totalUsed = Math.Max(0, _totalUsed - bytes);
            _rentedLeases = Math.Max(0, _rentedLeases - 1);
            changed = RecomputePressureLocked();
        }

        if (changed is not null)
        {
            NotifyPressure(changed.Value);
        }
    }

    private MemoryPressureLevel? RecomputePressureLocked()
    {
        var previous = _level;
        var ratio = _totalLimit <= 0 ? 1.0 : (double)_totalUsed / _totalLimit;
        var next = ratio switch
        {
            < 0.70 => MemoryPressureLevel.Normal,
            < 0.85 => MemoryPressureLevel.Elevated,
            < 0.95 => MemoryPressureLevel.Critical,
            _ => MemoryPressureLevel.Emergency,
        };
        if (next == previous)
        {
            return null;
        }

        _level = next;
        _pressureEvents++;
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.MemoryPressureChanged, $"内存压力级别变化：{next}（已用 {_totalUsed}/{_totalLimit} 字节）"));
        if (next is MemoryPressureLevel.Critical or MemoryPressureLevel.Emergency)
        {
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.MemoryCriticalDegraded, $"内存临界降级：{next}"));
        }

        return next;
    }

    private void NotifyPressure(MemoryPressureLevel level)
    {
        Action<MemoryPressureLevel>[] subscribers;
        lock (_sync)
        {
            subscribers = [.. _pressureSubscribers];
        }

        foreach (var subscriber in subscribers)
        {
            try
            {
                subscriber(level);
            }
            catch (Exception ex)
            {
                _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.MemoryLeaseRejected, $"内存压力订阅者异常：{ex.GetType().Name}", ex));
            }
        }
    }

    private void LogRejected(MemoryLeaseKind kind, string account, long bytes, string reason) =>
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.MemoryLeaseRejected, $"内存租约被拒绝：{kind} {account} 申请 {bytes} 字节（{reason}）"));

    private void RemovePressureSubscriber(Action<MemoryPressureLevel> subscriber)
    {
        lock (_sync)
        {
            _pressureSubscribers.Remove(subscriber);
        }
    }

    private void RemoveTrimCallback(Func<MemoryLeaseKind, long, CancellationToken, ValueTask> callback)
    {
        lock (_sync)
        {
            _trimCallbacks.Remove(callback);
        }
    }

    private sealed class Unsubscriber<T>(T target, Action<T> remove) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                remove(target);
            }
        }
    }
}
