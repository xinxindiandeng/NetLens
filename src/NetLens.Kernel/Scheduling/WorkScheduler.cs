namespace NetLens.Kernel.Scheduling;

using System.Diagnostics;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>
/// 统一任务调度器最小实现（主文档 §3.6.1 / §16.4）：每通道独立的有界优先级队列与并发闸门，
/// 支持拒绝/等待/丢弃最旧最低优先级三种溢出策略、排队与执行超时、排空与汇总采样。
/// 说明：<see cref="ThreadingKind.DedicatedThread"/> 与 <see cref="ThreadingKind.SingleLoop"/> 的执行载体
/// 在当前最小实现中统一使用线程池有界并发（通道并发闸门保证隔离），专用线程载体待后续按策略细化。
/// </summary>
public sealed class WorkScheduler : IWorkScheduler, IDisposable
{
    private const string Category = "NetLens.Kernel.Scheduling.WorkScheduler";
    private const int SampleCapacity = 256;

    private readonly ILogSink _log;
    private readonly IClock _clock;
    private readonly LaneState[] _lanes;
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly object _metricsSync = new();
    private readonly List<MetricSubscriber> _metricsSubscribers = [];
    private Timer? _metricsTimer;
    private int _disposed;

    /// <summary>创建调度器。</summary>
    /// <param name="options">调度配置（空使用默认值）。</param>
    /// <param name="policies">通道策略（空则按配置/默认值生成）。</param>
    /// <param name="log">日志落点（可选）。</param>
    /// <param name="clock">时钟（可选）。</param>
    public WorkScheduler(
        SchedulerOptions? options = null,
        IEnumerable<LanePolicy>? policies = null,
        ILogSink? log = null,
        IClock? clock = null)
    {
        var resolved = options ?? new SchedulerOptions();
        if (resolved.MaxParallelModuleInit <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxParallelModuleInit 必须大于 0。");
        }

        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
        var overrides = new Dictionary<WorkLane, LanePolicy>();
        if (policies is not null)
        {
            foreach (var policy in policies)
            {
                overrides[policy.Lane] = policy;
            }
        }

        _lanes = new LaneState[Enum.GetValues<WorkLane>().Length];
        foreach (var lane in Enum.GetValues<WorkLane>())
        {
            var policy = overrides.TryGetValue(lane, out var custom) ? custom : CreateDefaultPolicy(lane);
            ValidatePolicy(policy);
            _lanes[(int)lane] = new LaneState { Policy = policy };
        }
    }

    /// <inheritdoc />
    public async ValueTask RunAsync(Func<CancellationToken, ValueTask> work, ScheduleOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(options);
        var lane = GetLane(options, ct);
        var item = CreateItem(work, options, ct);
        await EnqueueAsync(lane, item, options, ct).ConfigureAwait(false);
        await WaitForItemAsync(lane, item, options, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<T> RunAsync<T>(Func<CancellationToken, ValueTask<T>> work, ScheduleOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(work);
        T result = default!;
        await RunAsync(
            async token =>
            {
                result = await work(token).ConfigureAwait(false);
            },
            options,
            ct).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public IReadOnlyList<LaneSnapshot> Snapshot()
    {
        var result = new LaneSnapshot[_lanes.Length];
        for (var i = 0; i < _lanes.Length; i++)
        {
            var lane = _lanes[i];
            lock (lane.Sync)
            {
                result[i] = new LaneSnapshot(
                    lane.Policy.Lane,
                    lane.Queue.Count,
                    lane.Active,
                    Math.Max(1, lane.Policy.MaxConcurrency),
                    lane.Completed,
                    lane.Rejected,
                    Percentile(lane.WaitSamples),
                    Percentile(lane.RunSamples));
            }
        }

        return result;
    }

    /// <inheritdoc />
    public async Task DrainAsync(WorkLane lane, TimeSpan timeout, CancellationToken ct)
    {
        if (timeout < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "排空超时不能为负。");
        }

        var state = GetLaneState(lane);
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            lock (state.Sync)
            {
                if (state.Queue.Count == 0 && state.Active == 0)
                {
                    return;
                }
            }

            if (Stopwatch.GetElapsedTime(started) >= timeout)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(10), ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public IDisposable SubscribeMetrics(Action<SchedulerMetrics> onSample)
    {
        ArgumentNullException.ThrowIfNull(onSample);
        var subscriber = new MetricSubscriber(this, onSample);
        lock (_metricsSync)
        {
            _metricsSubscribers.Add(subscriber);
            _metricsTimer ??= new Timer(static state => ((WorkScheduler)state!).SampleMetrics(), this, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }

        return subscriber;
    }

    /// <summary>释放调度器：停止指标采样并取消排队任务。</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        lock (_metricsSync)
        {
            _metricsTimer?.Dispose();
            _metricsTimer = null;
            _metricsSubscribers.Clear();
        }

        _disposeCts.Cancel();
        foreach (var lane in _lanes)
        {
            List<WorkItem> pending;
            lock (lane.Sync)
            {
                pending = [.. lane.Queue];
                lane.Queue.Clear();
                foreach (var waiter in lane.SpaceWaiters)
                {
                    waiter.TrySetResult(true);
                }

                lane.SpaceWaiters.Clear();
            }

            foreach (var item in pending)
            {
                item.Completion.TrySetException(new ObjectDisposedException(nameof(WorkScheduler)));
            }
        }

        _disposeCts.Dispose();
    }

    private static LanePolicy CreateDefaultPolicy(WorkLane lane) => lane switch
    {
        WorkLane.Realtime => new LanePolicy { Lane = lane, MaxConcurrency = 1, QueueCapacity = 512, Threading = ThreadingKind.SingleLoop, Overflow = WorkOverflowPolicy.Wait, DefaultTimeout = TimeSpan.FromSeconds(5) },
        WorkLane.Interactive => new LanePolicy { Lane = lane, MaxConcurrency = 4, QueueCapacity = 128, DefaultTimeout = TimeSpan.FromSeconds(10) },
        WorkLane.Pipeline => new LanePolicy { Lane = lane, MaxConcurrency = Math.Max(1, Environment.ProcessorCount / 2), QueueCapacity = 512, DefaultTimeout = TimeSpan.FromSeconds(30) },
        WorkLane.Batch => new LanePolicy { Lane = lane, MaxConcurrency = 2, QueueCapacity = 128, Overflow = WorkOverflowPolicy.Wait, DefaultTimeout = TimeSpan.FromMinutes(2) },
        WorkLane.Background => new LanePolicy { Lane = lane, MaxConcurrency = 2, QueueCapacity = 128, Overflow = WorkOverflowPolicy.DropOldestLowest, DefaultTimeout = TimeSpan.FromMinutes(5) },
        _ => new LanePolicy { Lane = lane, MaxConcurrency = 1, QueueCapacity = 64, Overflow = WorkOverflowPolicy.DropOldestLowest, DefaultTimeout = TimeSpan.FromSeconds(30) },
    };

    private static void ValidatePolicy(LanePolicy policy)
    {
        if (policy.MaxConcurrency <= 0 || policy.QueueCapacity <= 0 || policy.DefaultTimeout < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(policy), $"通道 {policy.Lane} 策略非法：并发/容量必须大于 0，默认超时不能为负。");
        }
    }

    private static WorkItem CreateItem(Func<CancellationToken, ValueTask> work, ScheduleOptions options, CancellationToken ct) =>
        new()
        {
            Work = work,
            Options = options,
            CallerToken = ct,
            Completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            EnqueuedAt = Stopwatch.GetTimestamp(),
        };

    private async ValueTask EnqueueAsync(LaneState lane, WorkItem item, ScheduleOptions options, CancellationToken ct)
    {
        var capacity = Math.Max(1, lane.Policy.QueueCapacity);
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            TaskCompletionSource<bool>? waiter = null;
            WorkItem? dropped = null;
            ErrorInfo? reject = null;
            var accepted = false;
            var disposed = false;
            lock (lane.Sync)
            {
                // 审计 AUD-01：Dispose 会唤醒等待腾位的排队者并清空队列，
                // 被唤醒者必须重新确认存活，否则会向已释放调度器的空队列插入任务并在停机后继续执行。
                if (Volatile.Read(ref _disposed) != 0)
                {
                    disposed = true;
                }
                else if (lane.Queue.Count < capacity)
                {
                    InsertByPriority(lane.Queue, item);
                    accepted = true;
                }
                else if (options.Overflow == WorkOverflowPolicy.DropOldestLowest && TryDropOldestLowest(lane, options.Priority, out dropped))
                {
                    InsertByPriority(lane.Queue, item);
                    accepted = true;
                }
                else if (options.Overflow == WorkOverflowPolicy.Wait)
                {
                    waiter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    lane.SpaceWaiters.Add(waiter);
                }
                else
                {
                    lane.Rejected++;
                    reject = new ErrorInfo(
                        ErrorKind.Timeout,
                        "sch.queue_full",
                        $"调度队列已满：{options.Lane}（容量 {capacity}），任务 {Describe(options)} 被拒绝。",
                        Retryable: true);
                }
            }

            ObjectDisposedException.ThrowIf(disposed, this);

            if (accepted)
            {
                if (dropped is not null)
                {
                    dropped.Completion.TrySetException(new NetLensException(CreateQueueError(ErrorKind.Timeout, "sch.dropped", $"任务被更高优先级抢占：{Describe(dropped.Options)}（通道 {options.Lane}）。")));
                }

                Pump(lane);
                return;
            }

            if (reject is not null)
            {
                LogWarn(LogEvents.SchedulerQueueFull, $"调度队列已满：{options.Lane}，拒绝任务 {Describe(options)}");
                throw new NetLensException(reject);
            }

            var waiterTask = waiter!.Task;
            var remaining = options.QueueTimeout is { } limit ? limit - Stopwatch.GetElapsedTime(started) : (TimeSpan?)null;
            if (remaining is { } left && left <= TimeSpan.Zero)
            {
                RejectWaiter(lane, waiter);
                LogWarn(LogEvents.SchedulerQueueFull, $"调度排队超时：{options.Lane}，任务 {Describe(options)}");
                throw new NetLensException(CreateQueueError(ErrorKind.Timeout, "sch.queue_timeout", $"排队等待超时：{options.Lane}，任务 {Describe(options)}。"));
            }

            try
            {
                if (remaining is { } waitLimit)
                {
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeoutCts.CancelAfter(waitLimit);
                    await waiterTask.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
                }
                else
                {
                    await waiterTask.WaitAsync(ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                RejectWaiter(lane, waiter);
                if (ct.IsCancellationRequested)
                {
                    throw;
                }

                LogWarn(LogEvents.SchedulerQueueFull, $"调度排队超时：{options.Lane}，任务 {Describe(options)}");
                throw new NetLensException(CreateQueueError(ErrorKind.Timeout, "sch.queue_timeout", $"排队等待超时：{options.Lane}，任务 {Describe(options)}。"));
            }
        }
    }

    private static void RejectWaiter(LaneState lane, TaskCompletionSource<bool> waiter)
    {
        lock (lane.Sync)
        {
            lane.SpaceWaiters.Remove(waiter);
            lane.Rejected++;
        }
    }

    private async ValueTask WaitForItemAsync(LaneState lane, WorkItem item, ScheduleOptions options, CancellationToken ct)
    {
        if (options.QueueTimeout is { } queueTimeout && queueTimeout > TimeSpan.Zero)
        {
            using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var delayTask = Task.Delay(queueTimeout, delayCts.Token);
            var finished = await Task.WhenAny(item.Completion.Task, delayTask).ConfigureAwait(false);
            if (finished != item.Completion.Task)
            {
                var removed = false;
                lock (lane.Sync)
                {
                    if (!item.Started && Remove(lane.Queue, item))
                    {
                        item.Cancelled = true;
                        lane.Rejected++;
                        ReleaseSpaceWaiter(lane);
                        removed = true;
                    }
                }

                if (removed)
                {
                    LogWarn(LogEvents.SchedulerQueueFull, $"调度排队超时：{options.Lane}，任务 {Describe(options)}（{queueTimeout.TotalMilliseconds:0} ms）");
                    throw new NetLensException(CreateQueueError(ErrorKind.Timeout, "sch.queue_timeout", $"排队等待超时：{options.Lane}，任务 {Describe(options)}。"));
                }

                ct.ThrowIfCancellationRequested();
            }
            else
            {
                delayCts.Cancel();
            }
        }

        try
        {
            await item.Completion.Task.ConfigureAwait(false);
        }
        catch (TaskCanceledException) when (item.Cancelled)
        {
            throw new NetLensException(CreateQueueError(ErrorKind.Timeout, "sch.queue_timeout", $"排队等待超时：{options.Lane}，任务 {Describe(options)}。"));
        }
    }

    private void Pump(LaneState lane)
    {
        while (true)
        {
            WorkItem? next;
            lock (lane.Sync)
            {
                if (lane.Queue.Count == 0 || lane.Active >= Math.Max(1, lane.Policy.MaxConcurrency))
                {
                    return;
                }

                next = lane.Queue.Dequeue();
                next.Started = true;
                lane.Active++;
                ReleaseSpaceWaiter(lane);
            }

            _ = ExecuteAsync(lane, next);
        }
    }

    private static void ReleaseSpaceWaiter(LaneState lane)
    {
        if (lane.SpaceWaiters.Count > 0)
        {
            var waiter = lane.SpaceWaiters[0];
            lane.SpaceWaiters.RemoveAt(0);
            waiter.TrySetResult(true);
        }
    }

    private async Task ExecuteAsync(LaneState lane, WorkItem item)
    {
        var waitMs = Stopwatch.GetElapsedTime(item.EnqueuedAt).TotalMilliseconds;
        var startedAt = Stopwatch.GetTimestamp();
        var timeout = item.Options.Timeout ?? lane.Policy.DefaultTimeout;
        CancellationTokenSource? linked = null;
        lock (lane.Sync)
        {
            // 审计 AUD-01：Dispose 在置位 _disposed 后会释放 _disposeCts；在通道锁内完成"存活检查 + 建立联动 CTS"，
            // 避免已释放的 CTS 被再次取 Token / Register（会抛 ObjectDisposedException 并让槽位泄漏）。
            if (Volatile.Read(ref _disposed) == 0)
            {
                linked = CancellationTokenSource.CreateLinkedTokenSource(item.CallerToken, _disposeCts.Token);
            }
            else
            {
                lane.Active--;
            }
        }

        if (linked is null)
        {
            item.Completion.TrySetException(new ObjectDisposedException(nameof(WorkScheduler)));
            return;
        }

        using var linkedSource = linked;
        if (timeout > TimeSpan.Zero)
        {
            linkedSource.CancelAfter(timeout);
        }

        try
        {
            await item.Work(linkedSource.Token).ConfigureAwait(false);
            item.Completion.TrySetResult();
        }
        catch (OperationCanceledException) when (item.CallerToken.IsCancellationRequested)
        {
            item.Completion.TrySetCanceled(item.CallerToken);
        }
        catch (OperationCanceledException) when (linkedSource.IsCancellationRequested)
        {
            item.Completion.TrySetException(new NetLensException(CreateQueueError(ErrorKind.Timeout, "sch.exec_timeout", $"任务执行超时：{Describe(item.Options)}（{timeout.TotalMilliseconds:0} ms）。")));
            LogWarn(LogEvents.SchedulerQueueFull, $"调度任务执行超时：{item.Options.Lane}，{Describe(item.Options)}");
        }
        catch (Exception ex)
        {
            item.Completion.TrySetException(ex);
            if (item.Options.Lane is WorkLane.Background or WorkLane.Maintenance)
            {
                _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.SchedulerInternalError, $"后台任务异常：{Describe(item.Options)} {ex.GetType().Name}", ex));
            }
        }
        finally
        {
            var runMs = Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
            lock (lane.Sync)
            {
                lane.Active--;
                lane.Completed++;
                Sample(lane.WaitSamples, waitMs);
                Sample(lane.RunSamples, runMs);
            }

            Pump(lane);
        }
    }

    private void SampleMetrics()
    {
        MetricSubscriber[] subscribers;
        lock (_metricsSync)
        {
            if (_metricsSubscribers.Count == 0)
            {
                return;
            }

            subscribers = [.. _metricsSubscribers];
        }

        var metrics = new SchedulerMetrics(_clock.UtcNow, Snapshot(), 0, 0);
        foreach (var subscriber in subscribers)
        {
            try
            {
                subscriber.Callback(metrics);
                subscriber.Failures = 0;
            }
            catch (Exception ex)
            {
                subscriber.Failures++;
                _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.SchedulerComponentFailed, "调度指标订阅者异常。", ex));
                if (subscriber.Failures >= 3)
                {
                    RemoveMetricSubscriber(subscriber);
                }
            }
        }
    }

    private void RemoveMetricSubscriber(MetricSubscriber subscriber)
    {
        lock (_metricsSync)
        {
            _metricsSubscribers.Remove(subscriber);
        }
    }

    private LaneState GetLaneState(WorkLane lane)
    {
        if (!Enum.IsDefined(lane))
        {
            throw new ArgumentOutOfRangeException(nameof(lane), $"未知通道：{lane}。");
        }

        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return _lanes[(int)lane];
    }

    private LaneState GetLane(ScheduleOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(options.Lane))
        {
            throw new ArgumentOutOfRangeException(nameof(options), $"未知通道：{options.Lane}。");
        }

        if (!Enum.IsDefined(options.Priority) || !Enum.IsDefined(options.Overflow))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "优先级或溢出策略枚举值非法。");
        }

        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return _lanes[(int)options.Lane];
    }

    private static void InsertByPriority(Queue<WorkItem> queue, WorkItem item)
    {
        if (queue.Count == 0)
        {
            queue.Enqueue(item);
            return;
        }

        var items = queue.ToArray();
        queue.Clear();
        var inserted = false;
        foreach (var existing in items)
        {
            if (!inserted && item.Options.Priority < existing.Options.Priority)
            {
                queue.Enqueue(item);
                inserted = true;
            }

            queue.Enqueue(existing);
        }

        if (!inserted)
        {
            queue.Enqueue(item);
        }
    }

    private static bool TryDropOldestLowest(LaneState lane, WorkPriority incomingPriority, out WorkItem? dropped)
    {
        dropped = lane.Queue
            .Where(item => item.Options.Priority >= incomingPriority)
            .OrderByDescending(item => item.Options.Priority)
            .ThenBy(item => item.EnqueuedAt)
            .FirstOrDefault();
        if (dropped is null)
        {
            return false;
        }

        Remove(lane.Queue, dropped);
        lane.Rejected++;
        return true;
    }

    private static bool Remove(Queue<WorkItem> queue, WorkItem item)
    {
        var found = false;
        var count = queue.Count;
        for (var i = 0; i < count; i++)
        {
            var existing = queue.Dequeue();
            if (ReferenceEquals(existing, item))
            {
                found = true;
                continue;
            }

            queue.Enqueue(existing);
        }

        return found;
    }

    private static void Sample(Queue<double> samples, double value)
    {
        if (samples.Count >= SampleCapacity)
        {
            samples.Dequeue();
        }

        samples.Enqueue(value);
    }

    private static double Percentile(Queue<double> samples)
    {
        if (samples.Count == 0)
        {
            return 0;
        }

        var sorted = samples.OrderBy(static value => value).ToArray();
        var rank = (int)Math.Ceiling(0.95 * sorted.Length) - 1;
        return Math.Round(sorted[Math.Clamp(rank, 0, sorted.Length - 1)], 3);
    }

    private static ErrorInfo CreateQueueError(ErrorKind kind, string code, string message) => new(kind, code, message, Retryable: true);

    private static string Describe(ScheduleOptions options) =>
        string.IsNullOrWhiteSpace(options.Name) ? "(未命名)" : options.Name;

    private void LogWarn(string code, string message) =>
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, code, message));

    private sealed class LaneState
    {
        public required LanePolicy Policy { get; init; }

        public object Sync { get; } = new();

        public Queue<WorkItem> Queue { get; } = new();

        public List<TaskCompletionSource<bool>> SpaceWaiters { get; } = [];

        public Queue<double> WaitSamples { get; } = new();

        public Queue<double> RunSamples { get; } = new();

        public int Active { get; set; }

        public long Completed { get; set; }

        public long Rejected { get; set; }
    }

    private sealed class WorkItem
    {
        public required Func<CancellationToken, ValueTask> Work { get; init; }

        public required ScheduleOptions Options { get; init; }

        public required TaskCompletionSource Completion { get; init; }

        public required CancellationToken CallerToken { get; init; }

        public long EnqueuedAt { get; init; }

        public bool Started { get; set; }

        public bool Cancelled { get; set; }
    }

    private sealed class MetricSubscriber : IDisposable
    {
        private readonly WorkScheduler _owner;
        private int _disposed;

        public MetricSubscriber(WorkScheduler owner, Action<SchedulerMetrics> callback)
        {
            _owner = owner;
            Callback = callback;
        }

        public Action<SchedulerMetrics> Callback { get; }

        public int Failures { get; set; }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _owner.RemoveMetricSubscriber(this);
            }
        }
    }
}
