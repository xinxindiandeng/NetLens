namespace NetLens.FullChain.Tests;

using System.Collections.Concurrent;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Scheduling;
using Xunit;

/// <summary>线程调度与内存治理：有界并发、优先级、溢出策略、超时/取消/释放、租约并发记账与压力回调。</summary>
public sealed class SchedulingAndMemoryTests
{
    [Fact]
    public async Task WorkScheduler_EnforcesMaxConcurrency_UnderBurst()
    {
        var ct = TestContext.Current.CancellationToken;
        using var scheduler = new WorkScheduler(policies:
        [
            new LanePolicy { Lane = WorkLane.Pipeline, MaxConcurrency = 2, QueueCapacity = 128, DefaultTimeout = TimeSpan.FromSeconds(10) },
        ]);
        var active = 0;
        var peak = 0;
        var enteredTwo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;

        var tasks = Enumerable.Range(0, 30).Select(_ => scheduler.RunAsync(
            async token =>
            {
                var now = Interlocked.Increment(ref active);
                UpdateMax(ref peak, now);
                if (Interlocked.Increment(ref started) == 2)
                {
                    enteredTwo.TrySetResult();
                }

                await Task.Delay(15, token).ConfigureAwait(true);
                Interlocked.Decrement(ref active);
            },
            new ScheduleOptions { Lane = WorkLane.Pipeline, Name = "burst", QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask()).ToArray();

        await enteredTwo.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(true);
        await Task.WhenAll(tasks).ConfigureAwait(true);

        Assert.Equal(2, peak);
        Assert.Equal(0, Volatile.Read(ref active));
        var snapshot = Lane(scheduler, WorkLane.Pipeline);
        Assert.Equal(WorkLane.Pipeline, snapshot.Lane);
        Assert.Equal(30, snapshot.CompletedTotal);
        Assert.Equal(0, snapshot.Active);
        Assert.Equal(0, snapshot.Queued);
        Assert.Equal(0, snapshot.RejectedTotal);
    }

    [Fact]
    public async Task WorkScheduler_RunsHigherPriorityFirst_AndPreservesFifoWithinPriority()
    {
        var ct = TestContext.Current.CancellationToken;
        using var scheduler = new WorkScheduler(policies:
        [
            new LanePolicy { Lane = WorkLane.Interactive, MaxConcurrency = 1, QueueCapacity = 16, DefaultTimeout = TimeSpan.FromSeconds(10) },
        ]);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order = new ConcurrentQueue<string>();

        var blocker = scheduler.RunAsync(
            async _ =>
            {
                firstStarted.TrySetResult();
                await releaseFirst.Task.ConfigureAwait(true);
            },
            new ScheduleOptions { Lane = WorkLane.Interactive, Name = "blocker", QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask();
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(true);

        Task Run(string name, WorkPriority priority) => scheduler.RunAsync(
            _ =>
            {
                order.Enqueue(name);
                return ValueTask.CompletedTask;
            },
            new ScheduleOptions { Lane = WorkLane.Interactive, Priority = priority, Name = name, QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask();

        // 故意乱序入队：低优先级先入，高优先级后入；同优先级两个任务验证 FIFO。
        var low = Run("low", WorkPriority.Low);
        var normal1 = Run("normal-1", WorkPriority.Normal);
        var high = Run("high", WorkPriority.High);
        var critical = Run("critical", WorkPriority.Critical);
        var normal2 = Run("normal-2", WorkPriority.Normal);

        Release(releaseFirst);
        await Task.WhenAll(blocker, low, normal1, high, critical, normal2).ConfigureAwait(true);

        Assert.Equal(["critical", "high", "normal-1", "normal-2", "low"], order.ToArray());
    }

    [Fact]
    public async Task WorkScheduler_DropOldestLowest_EvictsLowestPriority_AndRejectsWhenNoCandidate()
    {
        var ct = TestContext.Current.CancellationToken;
        using var scheduler = new WorkScheduler(policies:
        [
            new LanePolicy { Lane = WorkLane.Background, MaxConcurrency = 1, QueueCapacity = 1, DefaultTimeout = TimeSpan.FromSeconds(10) },
        ]);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = scheduler.RunAsync(
            async _ =>
            {
                firstStarted.TrySetResult();
                await releaseFirst.Task.ConfigureAwait(true);
            },
            new ScheduleOptions { Lane = WorkLane.Background, Name = "blocker", QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask();
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(true);

        var low = scheduler.RunAsync(
            _ => ValueTask.CompletedTask,
            new ScheduleOptions { Lane = WorkLane.Background, Priority = WorkPriority.Low, Name = "low", Overflow = WorkOverflowPolicy.DropOldestLowest, QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask();

        var high = scheduler.RunAsync(
            _ => ValueTask.CompletedTask,
            new ScheduleOptions { Lane = WorkLane.Background, Priority = WorkPriority.High, Name = "high", Overflow = WorkOverflowPolicy.DropOldestLowest, QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask();

        var dropped = await Assert.ThrowsAsync<NetLensException>(() => low).ConfigureAwait(true);
        Assert.Equal("sch.dropped", dropped.Code);

        // 队列里是 High，新来的 Normal 不在可丢弃范围（无 >= Normal 的旧任务）→ 被拒绝
        var rejected = await Assert.ThrowsAsync<NetLensException>(() => scheduler.RunAsync(
            _ => ValueTask.CompletedTask,
            new ScheduleOptions { Lane = WorkLane.Background, Priority = WorkPriority.Normal, Name = "normal", Overflow = WorkOverflowPolicy.DropOldestLowest, QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask()).ConfigureAwait(true);
        Assert.Equal("sch.queue_full", rejected.Code);
        Assert.True(rejected.Retryable);

        Release(releaseFirst);
        await Task.WhenAll(blocker, high).ConfigureAwait(true);
        var snapshot = Lane(scheduler, WorkLane.Background);
        Assert.Equal(0, snapshot.Active);
        Assert.Equal(0, snapshot.Queued);
        Assert.True(snapshot.RejectedTotal >= 2);
    }

    [Fact]
    public async Task WorkScheduler_QueueFullReject_AndQueueTimeout_ReturnStructuredErrors_AndLaneStaysUsable()
    {
        var ct = TestContext.Current.CancellationToken;
        using var scheduler = new WorkScheduler(policies:
        [
            new LanePolicy { Lane = WorkLane.Batch, MaxConcurrency = 1, QueueCapacity = 1, DefaultTimeout = TimeSpan.FromSeconds(10) },
        ]);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = scheduler.RunAsync(
            async _ =>
            {
                firstStarted.TrySetResult();
                await releaseFirst.Task.ConfigureAwait(true);
            },
            new ScheduleOptions { Lane = WorkLane.Batch, Name = "blocker", QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask();
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(true);

        var queued = scheduler.RunAsync(
            _ => ValueTask.CompletedTask,
            new ScheduleOptions { Lane = WorkLane.Batch, Name = "queued", Overflow = WorkOverflowPolicy.Reject, QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask();

        var rejected = await Assert.ThrowsAsync<NetLensException>(() => scheduler.RunAsync(
            _ => ValueTask.CompletedTask,
            new ScheduleOptions { Lane = WorkLane.Batch, Name = "overflow", Overflow = WorkOverflowPolicy.Reject, QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask()).ConfigureAwait(true);
        Assert.Equal("sch.queue_full", rejected.Code);
        Assert.True(rejected.Retryable);

        // 溢出策略 Wait + 很短排队超时：队列一直满 → 结构化 sch.queue_timeout
        var timedOut = await Assert.ThrowsAsync<NetLensException>(() => scheduler.RunAsync(
            _ => ValueTask.CompletedTask,
            new ScheduleOptions { Lane = WorkLane.Batch, Name = "waiting", Overflow = WorkOverflowPolicy.Wait, QueueTimeout = TimeSpan.FromMilliseconds(150) },
            ct).AsTask()).ConfigureAwait(true);
        Assert.Equal("sch.queue_timeout", timedOut.Code);

        Release(releaseFirst);
        await Task.WhenAll(blocker, queued).ConfigureAwait(true);

        var after = await scheduler.RunAsync(
            _ => ValueTask.FromResult(42),
            new ScheduleOptions { Lane = WorkLane.Batch, Name = "after", QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).ConfigureAwait(true);
        Assert.Equal(42, after);
    }

    [Fact]
    public async Task WorkScheduler_ExecutionTimeout_AndCallerCancellation_AreDistinguished_AndLaneRecovers()
    {
        var ct = TestContext.Current.CancellationToken;
        using var scheduler = new WorkScheduler(policies:
        [
            new LanePolicy { Lane = WorkLane.Interactive, MaxConcurrency = 1, QueueCapacity = 8, DefaultTimeout = TimeSpan.FromSeconds(10) },
        ]);

        var timedOut = await Assert.ThrowsAsync<NetLensException>(() => scheduler.RunAsync(
            async token => await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(true),
            new ScheduleOptions { Lane = WorkLane.Interactive, Name = "slow", Timeout = TimeSpan.FromMilliseconds(150), QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask()).ConfigureAwait(true);
        Assert.Equal("sch.exec_timeout", timedOut.Code);

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var cancelTask = scheduler.RunAsync(
            async token =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(true);
            },
            new ScheduleOptions { Lane = WorkLane.Interactive, Name = "cancel-me", Timeout = TimeSpan.FromSeconds(10), QueueTimeout = TimeSpan.FromSeconds(5) },
            cts.Token).AsTask();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(true);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelTask).ConfigureAwait(true);

        var boom = await Assert.ThrowsAsync<InvalidOperationException>(() => scheduler.RunAsync(
            _ => throw new InvalidOperationException("business failure"),
            new ScheduleOptions { Lane = WorkLane.Interactive, Name = "boom", QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask()).ConfigureAwait(true);
        Assert.Equal("business failure", boom.Message);

        // 超时/取消/异常之后通道仍可继续调度，且无活动任务残留
        var recovered = await scheduler.RunAsync(
            _ => ValueTask.FromResult("ok"),
            new ScheduleOptions { Lane = WorkLane.Interactive, Name = "recovered", QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).ConfigureAwait(true);
        Assert.Equal("ok", recovered);
        var snapshot = Lane(scheduler, WorkLane.Interactive);
        Assert.Equal(0, snapshot.Active);
        Assert.Equal(0, snapshot.Queued);
        Assert.Equal(4, snapshot.CompletedTotal);
    }

    [Fact]
    public async Task WorkScheduler_Dispose_FailsWaitersAndQueuedItems_AndRejectsNewWork()
    {
        var ct = TestContext.Current.CancellationToken;
        var scheduler = new WorkScheduler(policies:
        [
            new LanePolicy { Lane = WorkLane.Background, MaxConcurrency = 1, QueueCapacity = 4, DefaultTimeout = TimeSpan.FromSeconds(10) },
        ]);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = scheduler.RunAsync(
            async _ =>
            {
                firstStarted.TrySetResult();
                await releaseFirst.Task.ConfigureAwait(true);
            },
            new ScheduleOptions { Lane = WorkLane.Background, Name = "blocker", QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask();
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(true);

        var pending = scheduler.RunAsync(
            _ => ValueTask.CompletedTask,
            new ScheduleOptions { Lane = WorkLane.Background, Name = "pending", QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask();

        scheduler.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => pending).ConfigureAwait(true);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => scheduler.RunAsync(
            _ => ValueTask.CompletedTask,
            new ScheduleOptions { Lane = WorkLane.Background, Name = "after-dispose" },
            ct).AsTask()).ConfigureAwait(true);

        Release(releaseFirst);
        await blocker.ConfigureAwait(true);
    }

    [Fact]
    public async Task MemoryGovernor_ConcurrentLeases_KeepAccountingExact_AndRejectOverLimit()
    {
        var governor = new MemoryGovernor(new SchedulerOptions { MemoryBudgetMB = 1 });
        var snapshot0 = governor.Snapshot();
        Assert.Equal(1024 * 1024, snapshot0.TotalLimitBytes);
        Assert.Equal(256 * 1024, governor.GetLimit(MemoryLeaseKind.RingBuffer));

        // 单次超限直接拒绝
        Assert.Null(await governor.RentAsync(MemoryLeaseKind.RingBuffer, "oversize", 300 * 1024, wait: null, CancellationToken.None).ConfigureAwait(true));
        Assert.True(governor.Snapshot().RejectedRentals >= 1);

        var granted = 0;
        var tasks = Enumerable.Range(0, 12).Select(async worker =>
        {
            for (var i = 0; i < 60; i++)
            {
                var lease = await governor.RentAsync(
                    MemoryLeaseKind.RingBuffer,
                    $"worker-{worker}",
                    8 * 1024,
                    wait: null,
                    CancellationToken.None).ConfigureAwait(true);
                Assert.NotNull(lease);
                Interlocked.Increment(ref granted);
                Assert.True(lease!.TryResize(12 * 1024));
                Assert.True(lease.IsValid);
                await Task.Yield();
                lease.Dispose();
                lease.Dispose(); // 幂等释放，不得重复扣减
                Assert.False(lease.IsValid);
            }
        });
        await Task.WhenAll(tasks).ConfigureAwait(true);

        Assert.Equal(12 * 60, granted);
        var snapshot = governor.Snapshot();
        Assert.Equal(0, snapshot.TotalUsedBytes);
        Assert.Equal(0, snapshot.RentedLeases);
        Assert.All(snapshot.UsedByKind.Values, static used => Assert.Equal(0, used));
        Assert.True(snapshot.RejectedRentals >= 1);
    }

    [Fact]
    public async Task MemoryGovernor_WaitTimeout_Cancellation_AndReleasedLeaseUnblockWaiter()
    {
        var governor = new MemoryGovernor(new SchedulerOptions { MemoryBudgetMB = 1 });
        var holder = await governor.RentAsync(MemoryLeaseKind.Reassembly, "holder", 150 * 1024, wait: null, CancellationToken.None).ConfigureAwait(true);
        Assert.NotNull(holder);

        // 额度（15% = 157286）已占满：不带等待立即拒绝
        Assert.Null(await governor.RentAsync(MemoryLeaseKind.Reassembly, "blocked", 4096, wait: null, CancellationToken.None).ConfigureAwait(true));

        // 等待超时
        Assert.Null(await governor.RentAsync(MemoryLeaseKind.Reassembly, "timeout", 4096, wait: TimeSpan.FromMilliseconds(100), CancellationToken.None).ConfigureAwait(true));

        // 等待中被取消
        using var cts = new CancellationTokenSource();
        var waitingCancel = governor.RentAsync(MemoryLeaseKind.Reassembly, "cancel", 4096, wait: TimeSpan.FromSeconds(5), cts.Token).AsTask();
        await Task.Delay(30, CancellationToken.None).ConfigureAwait(true);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waitingCancel).ConfigureAwait(true);

        // 等待者：持有者释放后被唤醒并获准
        var waiter = governor.RentAsync(MemoryLeaseKind.Reassembly, "waiter", 4096, wait: TimeSpan.FromSeconds(5), CancellationToken.None).AsTask();
        await Task.Delay(50, CancellationToken.None).ConfigureAwait(true);
        holder!.Dispose();
        var lease = await waiter.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
        Assert.NotNull(lease);
        lease!.Dispose();

        // 非法参数
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => governor.RentAsync(MemoryLeaseKind.Cache, "neg", -1, null, CancellationToken.None).AsTask()).ConfigureAwait(true);
        await Assert.ThrowsAsync<ArgumentException>(() => governor.RentAsync(MemoryLeaseKind.Cache, " ", 1, null, CancellationToken.None).AsTask()).ConfigureAwait(true);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => governor.RentAsync(MemoryLeaseKind.Cache, "x", 1, TimeSpan.FromSeconds(-1), CancellationToken.None).AsTask()).ConfigureAwait(true);

        Assert.Equal(0, governor.Snapshot().TotalUsedBytes);
        Assert.Equal(0, governor.Snapshot().RentedLeases);
    }

    [Fact]
    public async Task MemoryGovernor_PressureTransitions_AndTrimCallbacks_AreConsistent()
    {
        var governor = new MemoryGovernor(new SchedulerOptions { MemoryBudgetMB = 1 });
        var levels = new ConcurrentQueue<MemoryPressureLevel>();
        var trimmedKinds = new ConcurrentQueue<MemoryLeaseKind>();
        using var pressureSubscription = governor.SubscribePressure(level => levels.Enqueue(level));
        using var trimSubscription = governor.SubscribeTrim((kind, _, _) =>
        {
            trimmedKinds.Enqueue(kind);
            return ValueTask.CompletedTask;
        });

        // RingBuffer 25% + PacketBatch 15% + Reassembly 15% + SearchIndex 10% + Cache 10% = 75% → Elevated
        var leases = new List<MemoryLease>();
        foreach (var (kind, bytes) in new[]
                 {
                     (MemoryLeaseKind.RingBuffer, 250 * 1024),
                     (MemoryLeaseKind.PacketBatch, 150 * 1024),
                     (MemoryLeaseKind.Reassembly, 150 * 1024),
                     (MemoryLeaseKind.SearchIndex, 100 * 1024),
                     (MemoryLeaseKind.Cache, 100 * 1024),
                 })
        {
            var lease = await governor.RentAsync(kind, "pressure", bytes, wait: null, CancellationToken.None).ConfigureAwait(true);
            Assert.NotNull(lease);
            leases.Add(lease!);
        }

        Assert.Equal(MemoryPressureLevel.Elevated, governor.Snapshot().Level);
        Assert.Contains(MemoryPressureLevel.Elevated, levels);
        Assert.True(governor.PressureEvents >= 1);

        var notified = await governor.RequestTrimAsync(MemoryPressureLevel.Emergency, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(Enum.GetValues<MemoryLeaseKind>().Length, notified);
        Assert.Equal(notified, trimmedKinds.Count);
        Assert.Equal(Enum.GetValues<MemoryLeaseKind>().Length, trimmedKinds.Distinct().Count());

        // 继续租满各类用途的限额：总占用逼近 100% → Critical / Emergency
        var rest = new List<MemoryLease>();
        foreach (var kind in new[]
                 {
                     MemoryLeaseKind.AiContext, MemoryLeaseKind.KnowledgeCache, MemoryLeaseKind.Plugin,
                     MemoryLeaseKind.DecodeBuffer, MemoryLeaseKind.RetainedPayload,
                 })
        {
            var lease = await governor.RentAsync(kind, "fill", governor.GetLimit(kind), wait: null, CancellationToken.None).ConfigureAwait(true);
            Assert.NotNull(lease);
            rest.Add(lease!);
        }

        Assert.Equal(MemoryPressureLevel.Emergency, governor.Snapshot().Level);
        Assert.Contains(MemoryPressureLevel.Critical, levels);
        Assert.Contains(MemoryPressureLevel.Emergency, levels);

        governor.SetLimit(MemoryLeaseKind.Plugin, 0);
        Assert.Equal(0, governor.GetLimit(MemoryLeaseKind.Plugin));
        Assert.Throws<ArgumentOutOfRangeException>(() => governor.SetLimit(MemoryLeaseKind.Plugin, -1));
        foreach (var lease in rest)
        {
            lease.Dispose();
        }

        foreach (var lease in leases)
        {
            lease.Dispose();
        }

        Assert.Equal(MemoryPressureLevel.Normal, governor.Snapshot().Level);
        Assert.Equal(0, governor.Snapshot().TotalUsedBytes);
    }

    [Fact]
    public async Task WorkScheduler_DisposeWhileWaitingForSpace_FailsWaiter_WithoutRunningWork()
    {
        var ct = TestContext.Current.CancellationToken;
        var scheduler = new WorkScheduler(policies:
        [
            new LanePolicy { Lane = WorkLane.Background, MaxConcurrency = 1, QueueCapacity = 1, Overflow = WorkOverflowPolicy.Wait, DefaultTimeout = TimeSpan.FromSeconds(10) },
        ]);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = scheduler.RunAsync(
            async _ =>
            {
                firstStarted.TrySetResult();
                await releaseFirst.Task.ConfigureAwait(true);
            },
            new ScheduleOptions { Lane = WorkLane.Background, Name = "blocker", Overflow = WorkOverflowPolicy.Wait, QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask();
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(true);

        // 占满队列
        var queued = scheduler.RunAsync(
            _ => ValueTask.CompletedTask,
            new ScheduleOptions { Lane = WorkLane.Background, Name = "queued", Overflow = WorkOverflowPolicy.Wait, QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask();

        // 第三个进入"等待腾位"分支
        var waiterWorkRan = 0;
        var waiting = scheduler.RunAsync(
            _ =>
            {
                Interlocked.Increment(ref waiterWorkRan);
                return ValueTask.CompletedTask;
            },
            new ScheduleOptions { Lane = WorkLane.Background, Name = "waiting", Overflow = WorkOverflowPolicy.Wait, QueueTimeout = TimeSpan.FromSeconds(5) },
            ct).AsTask();
        await Task.Delay(80, ct).ConfigureAwait(true);

        scheduler.Dispose();

        // 审计 AUD-01：被唤醒的等待者必须得到 ObjectDisposedException，而不是在停机后把任务塞进空队列执行
        await Assert.ThrowsAsync<ObjectDisposedException>(() => waiting).ConfigureAwait(true);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => queued).ConfigureAwait(true);
        Assert.Equal(0, Volatile.Read(ref waiterWorkRan));

        Release(releaseFirst);
        await blocker.ConfigureAwait(true);
    }

    private static void UpdateMax(ref int target, int value)
    {
        while (true)
        {
            var current = Volatile.Read(ref target);
            if (value <= current)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref target, value, current) == current)
            {
                return;
            }
        }
    }

    private static LaneSnapshot Lane(WorkScheduler scheduler, WorkLane lane) =>
        scheduler.Snapshot().Single(snapshot => snapshot.Lane == lane);

    private static void Release(TaskCompletionSource source) => source.TrySetResult();
}
