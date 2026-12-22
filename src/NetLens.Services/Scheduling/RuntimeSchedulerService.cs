namespace NetLens.Services.Scheduling;

using System.Diagnostics;
using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.Scheduling;

/// <summary>
/// 调度组合服务（主文档 §5 <c>RuntimeSchedulerService</c>）：对上层暴露四类调度的单一门面
/// （<see cref="IWorkScheduler"/>、<see cref="IMemoryGovernor"/>、<see cref="IProcessSupervisor"/> 与模块租约），
/// 编排模块引用计数租约/空闲温卸载、Background 预热、按压力级别触发回缩与关闭排空；
/// 不包含调度算法（算法在 Kernel 原语实现）。
/// </summary>
public sealed class RuntimeSchedulerService : IDisposable
{
    private const string Category = "NetLens.Services.Scheduling.RuntimeSchedulerService";

    private readonly IWorkScheduler _scheduler;
    private readonly IMemoryGovernor _memory;
    private readonly IProcessSupervisor _processes;
    private readonly IModuleRegistry _modules;
    private readonly IFaultReporter? _faults;
    private readonly ILogSink _log;
    private readonly IClock _clock;
    private readonly SchedulerOptions _options;
    private readonly object _leaseSync = new();
    private readonly Dictionary<string, int> _leaseCounts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> _pendingUnloads = new(StringComparer.Ordinal);
    private int _shutdown;

    /// <summary>构造调度服务。</summary>
    /// <param name="scheduler">任务调度契约。</param>
    /// <param name="memory">内存治理契约。</param>
    /// <param name="processes">进程监督契约。</param>
    /// <param name="modules">模块注册表。</param>
    /// <param name="faults">故障上报（可选）。</param>
    /// <param name="log">日志落点（可选）。</param>
    /// <param name="clock">时钟（可选）。</param>
    /// <param name="options">调度配置（可选，决定空闲温卸载阈值）。</param>
    public RuntimeSchedulerService(
        IWorkScheduler scheduler,
        IMemoryGovernor memory,
        IProcessSupervisor processes,
        IModuleRegistry modules,
        IFaultReporter? faults = null,
        ILogSink? log = null,
        IClock? clock = null,
        SchedulerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(modules);
        _scheduler = scheduler;
        _memory = memory;
        _processes = processes;
        _modules = modules;
        _faults = faults;
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
        _options = options ?? new SchedulerOptions();
        if (_options.WarmUnloadIdle < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "WarmUnloadIdle 不能为负。");
        }
    }

    /// <summary>任务调度契约（只读门面）。</summary>
    public IWorkScheduler Scheduler => _scheduler;

    /// <summary>内存治理契约（只读门面）。</summary>
    public IMemoryGovernor Memory => _memory;

    /// <summary>进程监督契约（只读门面）。</summary>
    public IProcessSupervisor Processes => _processes;

    /// <summary>获取模块租约：确保模块已加载并增加引用计数；必选模块不参与空闲卸载。</summary>
    /// <param name="moduleId">模块 ID。</param>
    /// <param name="reason">加载原因。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<ModuleLease> AcquireModuleAsync(string moduleId, ModuleLoadReason reason, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ct.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(reason))
        {
            throw new ArgumentOutOfRangeException(nameof(reason), $"未知加载原因：{reason}。");
        }

        if (Volatile.Read(ref _shutdown) != 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "sch.shutting_down", "调度器正在关闭，无法获取模块租约。"));
        }

        var module = await _modules.EnsureLoadedAsync(moduleId, ct).ConfigureAwait(false);
        if (module is null)
        {
            var error = new ErrorInfo(ErrorKind.NotFound, "sch.module_unavailable", $"模块不可用或未注册：{moduleId}。");
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.SchedulerComponentFailed, $"模块加载失败：{moduleId}"));
            ReportFault(FaultSeverity.Degraded, moduleId, "AcquireModule", error);
            throw new NetLensException(error);
        }

        CancellationTokenSource? pendingToDispose = null;
        lock (_leaseSync)
        {
            _leaseCounts.TryGetValue(moduleId, out var count);
            _leaseCounts[moduleId] = count + 1;
            if (_pendingUnloads.Remove(moduleId, out var pending))
            {
                pending.Cancel();
                pendingToDispose = pending;
            }
        }

        pendingToDispose?.Dispose();
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.SchedulerModuleLease, $"模块租约获取：{moduleId}（{reason}）"));
        return new ModuleLease(moduleId, OnModuleLeaseDisposed);
    }

    /// <summary>Background/Idle 低优先级预热：按 Startup 触发时机加载模块（失败隔离，不抛到调用方）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task WarmupAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var started = Stopwatch.GetTimestamp();
        var loaded = await _scheduler.RunAsync(
            async token =>
            {
                await _modules.LoadByTriggerAsync(ModuleLoadTrigger.Startup, null, token).ConfigureAwait(false);
                return _modules.Loaded.Count;
            },
            new ScheduleOptions
            {
                Lane = WorkLane.Background,
                Priority = WorkPriority.Idle,
                Name = "scheduler-warmup",
                QueueTimeout = null,
                Timeout = _options.ModuleInitTimeout + TimeSpan.FromSeconds(30),
            },
            ct).ConfigureAwait(false);
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.SchedulerWarmupPlanned, $"预热完成：已加载 {loaded} 个模块，耗时 {elapsed:0}ms"));
    }

    /// <summary>按指定压力级别在 Maintenance 通道执行一次回缩编排。</summary>
    /// <param name="level">压力级别。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task RebalanceAsync(MemoryPressureLevel level, CancellationToken ct)
    {
        if (!Enum.IsDefined(level))
        {
            throw new ArgumentOutOfRangeException(nameof(level), $"未知内存压力级别：{level}。");
        }

        ct.ThrowIfCancellationRequested();
        await _scheduler.RunAsync(
            async token =>
            {
                await ApplyTrimAsync(level, token).ConfigureAwait(false);
                _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.MemoryPressureChanged, $"压力回缩已应用：{level}"));
            },
            new ScheduleOptions
            {
                Lane = WorkLane.Maintenance,
                Priority = WorkPriority.Normal,
                Name = "scheduler-rebalance",
                QueueTimeout = null,
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>按当前压力级别触发一次缓存/缓冲回缩。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task RequestTrimAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var level = _memory.Snapshot().Level;
        await _scheduler.RunAsync(
            async token => await ApplyTrimAsync(level, token).ConfigureAwait(false),
            new ScheduleOptions
            {
                Lane = WorkLane.Maintenance,
                Priority = WorkPriority.Idle,
                Name = "scheduler-trim",
                QueueTimeout = null,
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>获取调度汇总快照（只读；不暴露内部对象）。</summary>
    public SchedulerMetrics Snapshot()
    {
        var pressureEvents = _memory is MemoryGovernor governor ? governor.PressureEvents : 0;
        var processSlots = _processes.Snapshot().Sum(static slot => slot.Active);
        return new SchedulerMetrics(_clock.UtcNow, _scheduler.Snapshot(), pressureEvents, processSlots);
    }

    /// <summary>关闭编排：排空主要通道、终止受管子进程并取消空闲卸载（幂等）。</summary>
    /// <param name="grace">宽限时间。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task ShutdownAsync(TimeSpan grace, CancellationToken ct)
    {
        if (grace < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(grace), "宽限时间不能为负。");
        }

        if (Interlocked.Exchange(ref _shutdown, 1) != 0)
        {
            return;
        }

        var drainTimeout = grace < TimeSpan.FromSeconds(1) ? grace : TimeSpan.FromSeconds(1);
        var errors = new List<string>();
        foreach (var lane in new[] { WorkLane.Realtime, WorkLane.Interactive, WorkLane.Pipeline, WorkLane.Batch })
        {
            try
            {
                await _scheduler.DrainAsync(lane, drainTimeout, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors.Add($"{lane}:{ex.GetType().Name}");
            }
        }

        try
        {
            await _processes.ShutdownAllAsync(grace, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            errors.Add($"process:{ex.GetType().Name}");
        }

        List<CancellationTokenSource> pending;
        lock (_leaseSync)
        {
            pending = [.. _pendingUnloads.Values];
            _pendingUnloads.Clear();
            _leaseCounts.Clear();
        }

        foreach (var cts in pending)
        {
            cts.Cancel();
            cts.Dispose();
        }

        if (errors.Count > 0)
        {
            var message = "关闭排空出现异常：" + string.Join(", ", errors);
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Error, Category, LogEvents.SchedulerInternalError, message));
            ReportFault(FaultSeverity.Degraded, "runtime-scheduler", "Shutdown", new ErrorInfo(ErrorKind.Timeout, "sch.shutdown_incomplete", message));
        }
    }

    /// <summary>释放服务：取消待处理的空闲卸载任务。</summary>
    public void Dispose()
    {
        Interlocked.Exchange(ref _shutdown, 1);
        List<CancellationTokenSource> pending;
        lock (_leaseSync)
        {
            pending = [.. _pendingUnloads.Values];
            _pendingUnloads.Clear();
        }

        foreach (var cts in pending)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private async Task ApplyTrimAsync(MemoryPressureLevel level, CancellationToken ct)
    {
        if (_memory is MemoryGovernor governor)
        {
            await governor.RequestTrimAsync(level, ct).ConfigureAwait(false);
            return;
        }

        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.MemoryLeaseRejected, $"内存治理器未提供回缩入口（{_memory.GetType().Name}），仅记录压力级别 {level}"));
    }

    private void OnModuleLeaseDisposed(ModuleLease lease)
    {
        if (Volatile.Read(ref _shutdown) != 0)
        {
            return;
        }

        var moduleId = lease.ModuleId;
        CancellationTokenSource? pendingToCancel = null;
        var schedule = false;
        lock (_leaseSync)
        {
            if (!_leaseCounts.TryGetValue(moduleId, out var count))
            {
                return;
            }

            count--;
            if (count > 0)
            {
                _leaseCounts[moduleId] = count;
            }
            else
            {
                _leaseCounts.Remove(moduleId);
                if (IsOptional(moduleId) && _modules.IsLoaded(moduleId) && !_pendingUnloads.ContainsKey(moduleId))
                {
                    var cts = new CancellationTokenSource();
                    _pendingUnloads[moduleId] = cts;
                    pendingToCancel = cts;
                    schedule = true;
                }
            }
        }

        if (schedule && pendingToCancel is not null)
        {
            _ = RunIdleUnloadAsync(moduleId, pendingToCancel);
        }
    }

    private bool IsOptional(string moduleId)
    {
        foreach (var descriptor in _modules.Descriptors)
        {
            if (string.Equals(descriptor.Id, moduleId, StringComparison.Ordinal))
            {
                return !descriptor.Required;
            }
        }

        return false;
    }

    private async Task RunIdleUnloadAsync(string moduleId, CancellationTokenSource cts)
    {
        var idle = _options.WarmUnloadIdle;
        try
        {
            await _scheduler.RunAsync(
                async token =>
                {
                    if (idle > TimeSpan.Zero)
                    {
                        await Task.Delay(idle, token).ConfigureAwait(false);
                    }

                    var stillIdle = false;
                    lock (_leaseSync)
                    {
                        if (!_leaseCounts.ContainsKey(moduleId))
                        {
                            stillIdle = true;
                            if (_pendingUnloads.TryGetValue(moduleId, out var current) && ReferenceEquals(current, cts))
                            {
                                _pendingUnloads.Remove(moduleId);
                            }
                        }
                    }

                    if (stillIdle && Volatile.Read(ref _shutdown) == 0)
                    {
                        await _modules.UnloadAsync(moduleId, token).ConfigureAwait(false);
                        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.SchedulerModuleLease, $"空闲温卸载：{moduleId}"));
                    }
                },
                new ScheduleOptions
                {
                    Lane = WorkLane.Maintenance,
                    Priority = WorkPriority.Idle,
                    Name = $"module-idle-unload:{moduleId}",
                    QueueTimeout = null,
                    Timeout = idle + TimeSpan.FromSeconds(15),
                },
                cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 租约重新获取/关闭时取消空闲卸载，属预期路径。
        }
        catch (ObjectDisposedException)
        {
            // 关闭后调度器已释放，属预期路径。
        }
        catch (Exception ex)
        {
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.SchedulerInternalError, $"空闲温卸载异常：{moduleId} {ex.GetType().Name}", ex));
            ReportFault(FaultSeverity.Recoverable, moduleId, "IdleUnload", new ErrorInfo(ErrorKind.Internal, "sch.unload_failed", $"空闲温卸载失败：{moduleId}。"));
        }
        finally
        {
            lock (_leaseSync)
            {
                if (_pendingUnloads.TryGetValue(moduleId, out var current) && ReferenceEquals(current, cts))
                {
                    _pendingUnloads.Remove(moduleId);
                }
            }

            cts.Dispose();
        }
    }

    private void ReportFault(FaultSeverity severity, string moduleId, string operation, ErrorInfo error) =>
        _faults?.Report(new FaultEvent(
            Guid.NewGuid(),
            _clock.UtcNow,
            severity,
            moduleId,
            operation,
            error,
            UserVisible: false,
            UserMessage: error.Message,
            TraceId: Guid.Empty));
}
