namespace NetLens.Kernel.Tests;

using NetLens.Kernel.Boundary;
using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Composition;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Diagnostics;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.Scheduling;
using Xunit;

/// <summary>调度/内存/进程/模块/故障内核原语的最小实现行为（无模块与服务依赖）。</summary>
public sealed class SchedulingPrimitivesTests
{
    [Fact]
    public async Task WorkScheduler_OrdersQueuedWorkByPriority_OnSingleConcurrencyLane()
    {
        var ct = TestContext.Current.CancellationToken;
        using var scheduler = new WorkScheduler(policies:
        [
            new LanePolicy { Lane = WorkLane.Interactive, MaxConcurrency = 1, QueueCapacity = 8, DefaultTimeout = TimeSpan.FromSeconds(5) },
        ]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order = new List<string>();
        var blocker = scheduler.RunAsync(
            async token =>
            {
                started.TrySetResult();
                await gate.Task.WaitAsync(token);
            },
            new ScheduleOptions { Lane = WorkLane.Interactive, Name = "blocker", QueueTimeout = null }, CancellationToken.None).AsTask();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        var low = scheduler.RunAsync(
            _ =>
            {
                lock (order)
                {
                    order.Add("low");
                }

                return ValueTask.CompletedTask;
            },
            new ScheduleOptions { Lane = WorkLane.Interactive, Priority = WorkPriority.Low, Name = "low", QueueTimeout = null }, CancellationToken.None).AsTask();
        var high = scheduler.RunAsync(
            _ =>
            {
                lock (order)
                {
                    order.Add("high");
                }

                return ValueTask.CompletedTask;
            },
            new ScheduleOptions { Lane = WorkLane.Interactive, Priority = WorkPriority.High, Name = "high", QueueTimeout = null }, CancellationToken.None).AsTask();
        gate.SetResult();
        await Task.WhenAll(blocker, low, high).WaitAsync(TimeSpan.FromSeconds(5), ct);

        Assert.Equal(["high", "low"], order);
        var lane = scheduler.Snapshot().Single(item => item.Lane == WorkLane.Interactive);
        Assert.Equal(3, lane.CompletedTotal);
        Assert.Equal(0, lane.Active);
        Assert.Equal(0, lane.Queued);
    }

    [Fact]
    public async Task WorkScheduler_QueueFull_RejectsWithSchQueueFull()
    {
        var ct = TestContext.Current.CancellationToken;
        using var scheduler = new WorkScheduler(policies:
        [
            new LanePolicy { Lane = WorkLane.Interactive, MaxConcurrency = 1, QueueCapacity = 1, DefaultTimeout = TimeSpan.FromSeconds(5) },
        ]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = scheduler.RunAsync(
            async token =>
            {
                started.TrySetResult();
                await gate.Task.WaitAsync(token);
            },
            new ScheduleOptions { Lane = WorkLane.Interactive, Name = "blocker", QueueTimeout = null }, CancellationToken.None).AsTask();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        var queued = scheduler.RunAsync(
            static _ => ValueTask.CompletedTask,
            new ScheduleOptions { Lane = WorkLane.Interactive, Name = "queued", QueueTimeout = null }, CancellationToken.None).AsTask();

        var ex = await Assert.ThrowsAsync<NetLensException>(async () =>
            await scheduler.RunAsync(
                static _ => ValueTask.CompletedTask,
                new ScheduleOptions { Lane = WorkLane.Interactive, Name = "overflow", Overflow = WorkOverflowPolicy.Reject, QueueTimeout = null }, ct));
        Assert.Equal("sch.queue_full", ex.Code);

        gate.SetResult();
        await Task.WhenAll(blocker, queued).WaitAsync(TimeSpan.FromSeconds(5), ct);
    }

    [Fact]
    public async Task WorkScheduler_ExecutionTimeout_ReportsSchExecTimeout()
    {
        var ct = TestContext.Current.CancellationToken;
        using var scheduler = new WorkScheduler();
        var ex = await Assert.ThrowsAsync<NetLensException>(async () =>
            await scheduler.RunAsync(
                async token =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), token);
                },
                new ScheduleOptions
                {
                    Lane = WorkLane.Interactive,
                    Name = "slow",
                    Timeout = TimeSpan.FromMilliseconds(40),
                    QueueTimeout = null,
                },
                ct));
        Assert.Equal("sch.exec_timeout", ex.Code);
    }

    [Fact]
    public async Task WorkScheduler_DropOldestLowest_PreemptsQueuedLowerPriorityTask()
    {
        var ct = TestContext.Current.CancellationToken;
        using var scheduler = new WorkScheduler(policies:
        [
            new LanePolicy
            {
                Lane = WorkLane.Background,
                MaxConcurrency = 1,
                QueueCapacity = 1,
                Overflow = WorkOverflowPolicy.DropOldestLowest,
                DefaultTimeout = TimeSpan.FromSeconds(5),
            },
        ]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = scheduler.RunAsync(
            async token =>
            {
                started.TrySetResult();
                await gate.Task.WaitAsync(token);
            },
            new ScheduleOptions { Lane = WorkLane.Background, Name = "blocker", QueueTimeout = null }, CancellationToken.None).AsTask();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        var low = scheduler.RunAsync(
            static _ => ValueTask.CompletedTask,
            new ScheduleOptions
            {
                Lane = WorkLane.Background,
                Priority = WorkPriority.Low,
                Name = "low",
                Overflow = WorkOverflowPolicy.DropOldestLowest,
                QueueTimeout = null,
            }, CancellationToken.None).AsTask();
        var high = scheduler.RunAsync(
            static _ => ValueTask.CompletedTask,
            new ScheduleOptions
            {
                Lane = WorkLane.Background,
                Priority = WorkPriority.High,
                Name = "high",
                Overflow = WorkOverflowPolicy.DropOldestLowest,
                QueueTimeout = null,
            }, CancellationToken.None).AsTask();
        gate.SetResult();

        var dropped = await Assert.ThrowsAsync<NetLensException>(async () => await low.WaitAsync(TimeSpan.FromSeconds(5), ct));
        Assert.Equal("sch.dropped", dropped.Code);
        await Task.WhenAll(blocker, high).WaitAsync(TimeSpan.FromSeconds(5), ct);
    }

    [Fact]
    public async Task WorkScheduler_RunGeneric_ReturnsValue_AndDrainCompletes()
    {
        var ct = TestContext.Current.CancellationToken;
        using var scheduler = new WorkScheduler();
        var value = await scheduler.RunAsync(
            static _ => ValueTask.FromResult(42),
            new ScheduleOptions { Lane = WorkLane.Batch, Name = "value", QueueTimeout = null },
            ct);
        Assert.Equal(42, value);
        await scheduler.DrainAsync(WorkLane.Batch, TimeSpan.FromSeconds(2), ct);
        Assert.Equal(1, scheduler.Snapshot().Single(item => item.Lane == WorkLane.Batch).CompletedTotal);
    }

    [Fact]
    public async Task MemoryGovernor_Rent_RejectsOverLimit_ResizeAndReleaseUpdateAccounting()
    {
        var ct = TestContext.Current.CancellationToken;
        var governor = new MemoryGovernor(new SchedulerOptions { MemoryBudgetMB = 1 });
        var ringBufferLimit = governor.GetLimit(MemoryLeaseKind.RingBuffer);
        Assert.Equal(256 * 1024, ringBufferLimit);

        var lease = await governor.RentAsync(MemoryLeaseKind.RingBuffer, "capture", 200_000, ct: ct);
        Assert.NotNull(lease);
        Assert.True(lease!.IsValid);
        Assert.Equal(200_000, lease.Bytes);

        var rejected = await governor.RentAsync(MemoryLeaseKind.RingBuffer, "capture", 100_000, ct: ct);
        Assert.Null(rejected);
        var snapshot = governor.Snapshot();
        Assert.Equal(200_000, snapshot.TotalUsedBytes);
        Assert.Equal(1, snapshot.RejectedRentals);
        Assert.Equal(1, snapshot.RentedLeases);

        Assert.True(lease.TryResize(150_000));
        Assert.Equal(150_000, governor.Snapshot().TotalUsedBytes);
        Assert.Equal(150_000, governor.Snapshot().UsedByKind[MemoryLeaseKind.RingBuffer]);

        lease.Dispose();
        lease.Dispose();
        var after = governor.Snapshot();
        Assert.Equal(0, after.TotalUsedBytes);
        Assert.Equal(0, after.RentedLeases);
        Assert.False(lease.IsValid);
        Assert.False(lease.TryResize(1));
    }

    [Fact]
    public async Task MemoryGovernor_PressureNotifications_AndTrimCallbacks()
    {
        var ct = TestContext.Current.CancellationToken;
        var governor = new MemoryGovernor(new SchedulerOptions { MemoryBudgetMB = 1 });
        var levels = new List<MemoryPressureLevel>();
        using var pressureSubscription = governor.SubscribePressure(level =>
        {
            lock (levels)
            {
                levels.Add(level);
            }
        });
        var trimmed = new List<(MemoryLeaseKind Kind, long Target)>();
        using var trimSubscription = governor.SubscribeTrim((kind, target, _) =>
        {
            lock (trimmed)
            {
                trimmed.Add((kind, target));
            }

            return ValueTask.CompletedTask;
        });

        // 1 MB 预算下 RingBuffer 上限 256 KB；租 200 KB 使总占用达到约 19.5%，仍在 Normal。
        var lease = await governor.RentAsync(MemoryLeaseKind.RingBuffer, "capture", 200_000, ct: ct);
        Assert.NotNull(lease);
        Assert.Equal(MemoryPressureLevel.Normal, governor.Snapshot().Level);
        Assert.Empty(levels);

        // 调整到约 85.8% 预算后触发 Critical 通知（85%–95% 区间），再回到 0 触发 Normal。
        Assert.True(lease!.TryResize(900_000));
        Assert.Equal(MemoryPressureLevel.Critical, governor.Snapshot().Level);
        Assert.Contains(MemoryPressureLevel.Critical, levels);

        var notified = await governor.RequestTrimAsync(MemoryPressureLevel.Elevated, ct);
        Assert.Equal(Enum.GetValues<MemoryLeaseKind>().Length, notified);
        Assert.All(trimmed, item =>
        {
            var limit = governor.GetLimit(item.Kind);
            Assert.Equal(limit / 4, item.Target);
        });

        lease.Dispose();
        Assert.Equal(1, levels.Count(level => level == MemoryPressureLevel.Normal));
    }

    [Fact]
    public async Task MemoryGovernor_RejectsInvalidArguments()
    {
        var ct = TestContext.Current.CancellationToken;
        var governor = new MemoryGovernor(new SchedulerOptions { MemoryBudgetMB = 1 });
        Assert.Throws<ArgumentOutOfRangeException>(() => governor.SetLimit(MemoryLeaseKind.Cache, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => governor.SetLimit((MemoryLeaseKind)999, 1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await governor.RentAsync(MemoryLeaseKind.Cache, "cache", -1, ct: ct));
    }

    [Fact]
    public async Task ProcessSupervisor_InvalidSpec_ThrowsValidation()
    {
        using var supervisor = new ProcessSupervisor();
        var ex = await Assert.ThrowsAsync<NetLensException>(async () =>
            await supervisor.StartAsync(new ProcessSpec(), TestContext.Current.CancellationToken));
        Assert.Equal("prc.invalid_spec", ex.Code);
    }

    [Fact]
    public async Task ProcessSupervisor_RunsProcess_ReadsStdoutAndReportsExit()
    {
        var ct = TestContext.Current.CancellationToken;
        using var supervisor = new ProcessSupervisor();
        var (fileName, arguments) = EchoCommand();
        var handle = await supervisor.StartAsync(
            new ProcessSpec
            {
                SlotKey = "echo-test",
                FileName = fileName,
                Arguments = arguments,
            },
            ct);
        Assert.True(handle.Pid > 0);
        var lines = new List<string>();
        await foreach (var line in handle.ReadLinesAsync(ct))
        {
            lines.Add(line);
        }

        Assert.Contains(lines, line => line.Contains("netlens-hello", StringComparison.OrdinalIgnoreCase));
        var exitCode = await handle.Exited.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Equal(0, exitCode);
        var slot = supervisor.Snapshot().Single(item => item.SlotKey == "echo-test");
        Assert.Equal(0, slot.Active);
        Assert.Equal(4, slot.Max);
        Assert.Equal(0, slot.Restarts);
    }

    [Fact]
    public async Task ProcessSupervisor_SlotLimit_RejectsSecondProcess_ThenShutdownKills()
    {
        var ct = TestContext.Current.CancellationToken;
        using var supervisor = new ProcessSupervisor(slotLimits: new Dictionary<string, int> { ["ping-slot"] = 1 });
        var (fileName, arguments) = LongRunningCommand();
        var spec = new ProcessSpec
        {
            SlotKey = "ping-slot",
            FileName = fileName,
            Arguments = arguments,
            RedirectStdIn = false,
        };
        var first = await supervisor.StartAsync(spec, ct);
        var rejected = await Assert.ThrowsAsync<NetLensException>(async () =>
            await supervisor.StartAsync(spec, ct));
        Assert.Equal("prc.slot_full", rejected.Code);
        Assert.Equal(1, supervisor.Snapshot().Single().Active);

        await supervisor.ShutdownAllAsync(TimeSpan.FromMilliseconds(50), ct);
        await first.Exited.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Equal(0, supervisor.Snapshot().Single().Active);
    }

    // 跨平台测试命令：Windows 用 cmd.exe + ping，类 Unix 用 /bin/sh + sleep，避免测试依赖 Windows 专有可执行文件。
    private static (string FileName, string[] Arguments) EchoCommand()
    {
        if (OperatingSystem.IsWindows())
        {
            var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            var ping = Path.Combine(Environment.SystemDirectory, "ping.exe");
            Assert.True(File.Exists(cmd), "未能定位 cmd.exe。");
            return (cmd, ["/c", $"echo netlens-hello & {ping} -n 2 127.0.0.1 >nul"]);
        }

        const string shell = "/bin/sh";
        Assert.True(File.Exists(shell), "未能定位 /bin/sh。");
        return (shell, ["-c", "echo netlens-hello; sleep 1"]);
    }

    private static (string FileName, string[] Arguments) LongRunningCommand()
    {
        if (OperatingSystem.IsWindows())
        {
            var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            Assert.True(File.Exists(cmd), "未能定位 cmd.exe。");
            return (cmd, ["/c", "ping -n 20 127.0.0.1 >nul"]);
        }

        const string shell = "/bin/sh";
        Assert.True(File.Exists(shell), "未能定位 /bin/sh。");
        return (shell, ["-c", "sleep 20"]);
    }

    [Fact]
    public async Task InMemoryModuleRegistry_LoadsOnce_AndIsolatesFailures()
    {
        var ct = TestContext.Current.CancellationToken;
        var ok = new TestModule("test-ok", ModuleLoadTrigger.Startup);
        var failing = new TestModule("test-fail", ModuleLoadTrigger.OnFeatureUse, throwOnStart: true);
        var registry = new InMemoryModuleRegistry([ok, failing]);

        var first = await registry.EnsureLoadedAsync("test-ok", ct);
        var second = await registry.EnsureLoadedAsync("test-ok", ct);
        Assert.Same(ok, first);
        Assert.Same(ok, second);
        Assert.Equal(1, ok.StartCalls);
        Assert.True(registry.IsLoaded("test-ok"));
        Assert.Equal(2, registry.Descriptors.Count);

        var failed = await registry.EnsureLoadedAsync("test-fail", ct);
        Assert.Null(failed);
        Assert.False(registry.IsLoaded("test-fail"));
        Assert.Null(await registry.EnsureLoadedAsync("missing", ct));
        Assert.Throws<ArgumentException>(() => new InMemoryModuleRegistry([new TestModule("dup"), new TestModule("dup")]));
    }

    [Fact]
    public async Task InMemoryModuleRegistry_LoadByTrigger_UnloadsAndAttachesContext()
    {
        var ct = TestContext.Current.CancellationToken;
        var startup = new TestModule("test-startup", ModuleLoadTrigger.Startup);
        var feature = new TestModule("test-feature", ModuleLoadTrigger.OnFeatureUse);
        var registry = new InMemoryModuleRegistry([startup, feature]);
        var graph = new ComponentRegistry().Build();
        registry.Attach(new ModuleContext(
            graph,
            registry,
            new Dictionary<string, object>(),
            NullLogSink.Instance,
            new TypedEventBus(),
            HostProfile.Cli));

        await registry.LoadByTriggerAsync(ModuleLoadTrigger.Startup, null, ct);
        Assert.True(registry.IsLoaded("test-startup"));
        Assert.False(registry.IsLoaded("test-feature"));
        Assert.Equal(1, startup.InitializeCalls);
        Assert.Equal(1, startup.StartCalls);

        await registry.LoadByTriggerAsync(ModuleLoadTrigger.OnFeatureUse, null, ct);
        Assert.True(registry.IsLoaded("test-feature"));

        await registry.UnloadAsync("test-startup", ct);
        Assert.False(registry.IsLoaded("test-startup"));
        Assert.Equal(1, startup.StopCalls);
        graph.Dispose();
    }

    [Fact]
    public void InMemoryFaultReporter_KeepsMostRecentWithinCapacity()
    {
        var reporter = new InMemoryFaultReporter(capacity: 3);
        for (var i = 0; i < 5; i++)
        {
            reporter.Report(new FaultEvent(
                Guid.NewGuid(),
                DateTimeOffset.UnixEpoch,
                FaultSeverity.Recoverable,
                "test",
                $"op-{i}",
                new ErrorInfo(ErrorKind.Internal, "test.fault", $"fault-{i}"),
                UserVisible: false,
                UserMessage: $"fault-{i}",
                TraceId: Guid.Empty));
        }

        var recent = reporter.Recent(10);
        Assert.Equal(3, recent.Count);
        Assert.Equal(["op-2", "op-3", "op-4"], recent.Select(item => item.Operation).ToArray());
        Assert.Empty(reporter.Recent(0));
    }

    [Fact]
    public void InMemoryComponentHostRegistry_Register_ResolvesAndRejectsDuplicates()
    {
        var registry = new InMemoryComponentHostRegistry();
        Assert.Empty(registry.Components);
        Assert.False(registry.TryGet("missing", out _));
        Assert.Throws<NetLensException>(() => registry.GetHost("missing"));

        var descriptor = new HostedComponentDescriptor(
            "worker-a",
            "Worker A",
            HostedComponentKind.Worker,
            "worker-a.exe",
            [HostProfile.Cli],
            ModuleLoadTrigger.OnDemand,
            BindingMode.InProc,
            "NetLens.Contract.Worker",
            1,
            0,
            new HashSet<string>(StringComparer.Ordinal),
            new WorkerLimits(64, 20, 2, 8, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5)),
            new RestartPolicy(),
            TimeSpan.FromMinutes(5),
            Optional: true,
            RequiresElevation: false);
        var host = new StubComponentHost("worker-a");
        registry.Register(descriptor, () => host);
        Assert.True(registry.TryGet("worker-a", out var found));
        Assert.Same(descriptor, found);
        Assert.Same(host, registry.GetHost("worker-a"));
        Assert.Throws<NetLensException>(() => registry.Register(descriptor, () => host));
    }

    private sealed class TestModule : IModule
    {
        private readonly bool _throwOnStart;

        public TestModule(string id, ModuleLoadTrigger trigger = ModuleLoadTrigger.OnFeatureUse, bool throwOnStart = false)
        {
            _throwOnStart = throwOnStart;
            Descriptor = new ModuleDescriptor(id, id, "NetLens.Tests", Required: false, trigger, SizeBudgetKB: 1);
        }

        public IModuleDescriptor Descriptor { get; }

        public int InitializeCalls { get; private set; }

        public int StartCalls { get; private set; }

        public int StopCalls { get; private set; }

        public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct)
        {
            InitializeCalls++;
            return ValueTask.CompletedTask;
        }

        public ValueTask StartAsync(CancellationToken ct)
        {
            StartCalls++;
            if (_throwOnStart)
            {
                throw new InvalidOperationException("start failed");
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask StopAsync(CancellationToken ct)
        {
            StopCalls++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubComponentHost : IComponentHost
    {
        public StubComponentHost(string componentId) => ComponentId = componentId;

        public string ComponentId { get; }

        public ComponentState State => ComponentState.NotStarted;

        public event Action<ComponentState>? StateChanged
        {
            add { }
            remove { }
        }

        public ValueTask EnsureStartedAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask<ComponentHealth> ProbeAsync(CancellationToken ct) => ValueTask.FromResult(new ComponentHealth(
            ComponentId,
            ComponentState.NotStarted,
            null,
            TimeSpan.Zero,
            0,
            null,
            null,
            new BoundaryMetrics(0, 0, 0, 0, 0, 0, 0, 0, 0)));

        public ValueTask RestartAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
    }
}
