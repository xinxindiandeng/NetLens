namespace NetLens.Services.Update;

using System.Diagnostics;
using NetLens.Kernel.Boundary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 热插热门面（主文档 §5 / §19.13 <c>HotSwapService</c>）：列出可热插拔组件与运行态、预检、执行切换、
/// 按组件回滚并转发结果事件；策略与切换实现在 <see cref="IHotSwapCoordinator"/> 的模块实现内，不依赖 <see cref="UpdateService"/>。
/// </summary>
public sealed class HotSwapService
{
    private const string Category = "NetLens.Services.Update.HotSwapService";

    private readonly IHotSwapCoordinator _coordinator;
    private readonly IComponentHostRegistry _hosts;
    private readonly IModuleRegistry _modules;
    private readonly IUpdateStateStore _states;
    private readonly IClock _clock;
    private readonly ILogSink _log;
    private readonly IFaultReporter? _faults;

    /// <summary>构造热插拔服务。</summary>
    /// <param name="coordinator">热插拔协调契约。</param>
    /// <param name="hosts">组件宿主登记表。</param>
    /// <param name="modules">模块注册表。</param>
    /// <param name="states">更新状态存储契约。</param>
    /// <param name="clock">时钟（可选）。</param>
    /// <param name="log">日志落点（可选）。</param>
    /// <param name="faults">故障上报（可选）。</param>
    public HotSwapService(
        IHotSwapCoordinator coordinator,
        IComponentHostRegistry hosts,
        IModuleRegistry modules,
        IUpdateStateStore states,
        IClock? clock = null,
        ILogSink? log = null,
        IFaultReporter? faults = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(hosts);
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(states);
        _coordinator = coordinator;
        _hosts = hosts;
        _modules = modules;
        _states = states;
        _clock = clock ?? SystemClock.Instance;
        _log = log ?? NullLogSink.Instance;
        _faults = faults;
    }

    /// <summary>热插拔结果事件（成功与失败均转发）。</summary>
    public event Action<HotSwapResult>? HotSwapCompleted;

    /// <summary>列出可热插拔组件与运行态快照（协调器无快照时按已登记宿主列出保守状态）。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<IReadOnlyList<ComponentRuntimeInfo>> ListComponentsAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var snapshot = _coordinator.Snapshot();
        if (snapshot.Count > 0)
        {
            return Task.FromResult(snapshot);
        }

        IReadOnlyList<ComponentRuntimeInfo> fallback = [.. _hosts.Components.Select(descriptor => new ComponentRuntimeInfo(
            descriptor.Id,
            descriptor.DisplayName,
            UpdateComponentKind.Module,
            ResolveVersion(descriptor.Id),
            null,
            HotSwapMode.None,
            ResolveState(descriptor.Id),
            false,
            "热插拔切换未实现（模块骨架）。",
            0,
            null,
            null))];
        return Task.FromResult(fallback);
    }

    /// <summary>热插拔预检。</summary>
    /// <param name="componentId">组件 ID。</param>
    /// <param name="targetVersion">目标版本（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<HotSwapPreflight> PreflightAsync(string componentId, string? targetVersion, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(componentId);
        ct.ThrowIfCancellationRequested();
        var result = await _coordinator.PreflightAsync(new HotSwapRequest(componentId, targetVersion), ct).ConfigureAwait(false);
        if (!result.CanSwap && result.Blockers.Any(static blocker => blocker.Severity == UpdateBlockerSeverity.Blocker))
        {
            LogWarn(LogEvents.UpdateEnvironmentBlocked, $"热插拔预检不可执行：{componentId}（{string.Join("；", result.Blockers.Select(static blocker => blocker.Code))}）");
        }

        return result;
    }

    /// <summary>执行热插拔切换：失败/异常返回结构化结果并转发事件；成功时更新组件版本状态。</summary>
    /// <param name="request">热插拔请求。</param>
    /// <param name="progress">进度回调（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<HotSwapResult> SwapAsync(HotSwapRequest request, IProgress<HotSwapProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ComponentId))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "update.hotswap_invalid_component", "组件 ID 不能为空。"));
        }

        ct.ThrowIfCancellationRequested();
        var started = Stopwatch.GetTimestamp();
        HotSwapResult result;
        try
        {
            result = await _coordinator.SwapAsync(request, progress, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (NetLensException ex)
        {
            LogError(LogEvents.UpdateHotSwapFailed, $"热插拔失败：{request.ComponentId} {ex.Error.Message}");
            ReportFault(FaultSeverity.Degraded, request.ComponentId, "Swap", ex.Error);
            result = new HotSwapResult(false, request.ComponentId, null, request.TargetVersion, HotSwapStage.Failed, false, Stopwatch.GetElapsedTime(started), [], ex.Error);
        }
        catch (Exception ex)
        {
            var error = new ErrorInfo(ErrorKind.Internal, "update.hotswap_exception", $"热插拔异常：{ex.GetType().Name}。");
            LogError(LogEvents.UpdateHotSwapFailed, $"热插拔异常：{request.ComponentId} {ex.GetType().Name}");
            ReportFault(FaultSeverity.Degraded, request.ComponentId, "Swap", error);
            result = new HotSwapResult(false, request.ComponentId, null, request.TargetVersion, HotSwapStage.Failed, false, Stopwatch.GetElapsedTime(started), [], error);
        }

        if (!result.IsSuccess)
        {
            var error = result.Error ?? new ErrorInfo(ErrorKind.Unsupported, "update.hotswap_failed", "热插拔切换失败。");
            LogError(LogEvents.UpdateHotSwapFailed, $"热插拔失败：{request.ComponentId} {error.Message}");
            ReportFault(FaultSeverity.Degraded, request.ComponentId, "Swap", error);
            result = result with { Error = error, FinalStage = HotSwapStage.Failed };
            RaiseCompleted(result);
            return result;
        }

        LogInfo(LogEvents.UpdateApplied, $"热插拔提交完成：{request.ComponentId} {result.FromVersion ?? "?"}→{result.ToVersion ?? "?"}");
        if (!string.IsNullOrWhiteSpace(result.ToVersion))
        {
            try
            {
                var state = await _states.LoadAsync(ct).ConfigureAwait(false);
                var versions = new Dictionary<string, string>(state.ComponentVersions, StringComparer.Ordinal)
                {
                    [request.ComponentId] = result.ToVersion,
                };
                await _states.SaveAsync(state with { ComponentVersions = versions, Stage = UpdateStage.Completed }, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NetLensException)
            {
                var warning = $"组件版本状态保存失败：{ex.Message}";
                LogError(LogEvents.UpdateHotSwapFailed, warning);
                ReportFault(FaultSeverity.Recoverable, request.ComponentId, "SaveState", new ErrorInfo(ErrorKind.Storage, "update.state_save_failed", warning));
                result = result with { Warnings = [.. result.Warnings, warning] };
            }
        }

        RaiseCompleted(result);
        return result;
    }

    /// <summary>按组件回滚上一次热插拔。</summary>
    /// <param name="componentId">组件 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<bool> RollbackAsync(string componentId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(componentId);
        ct.ThrowIfCancellationRequested();
        var ok = await _coordinator.RollbackAsync(componentId, ct).ConfigureAwait(false);
        if (ok)
        {
            LogInfo(LogEvents.UpdateRollbackCompleted, $"热插拔回滚完成：{componentId}");
        }
        else
        {
            LogError(LogEvents.UpdateRollbackFailed, $"热插拔回滚失败：{componentId}");
            ReportFault(FaultSeverity.Degraded, componentId, "Rollback", new ErrorInfo(ErrorKind.Unsupported, "update.hotswap_rollback_failed", $"热插拔回滚失败：{componentId}。"));
        }

        return ok;
    }

    private string ResolveVersion(string componentId)
    {
        var descriptor = _modules.Descriptors.FirstOrDefault(item => string.Equals(item.Id, componentId, StringComparison.Ordinal));
        if (descriptor is null)
        {
            return "unknown";
        }

        var assembly = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(candidate => string.Equals(candidate.GetName().Name, descriptor.AssemblyName, StringComparison.Ordinal));
        return assembly?.GetName().Version?.ToString() ?? "unknown";
    }

    private ComponentState ResolveState(string componentId)
    {
        try
        {
            return _hosts.GetHost(componentId).State;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NetLensException or KeyNotFoundException)
        {
            return ComponentState.NotStarted;
        }
    }

    private void RaiseCompleted(HotSwapResult result)
    {
        var handlers = HotSwapCompleted;
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList().Cast<Action<HotSwapResult>>())
        {
            try
            {
                handler(result);
            }
            catch (Exception ex)
            {
                LogWarn(LogEvents.UpdateHotSwapFailed, $"热插拔完成订阅者异常：{ex.GetType().Name}");
            }
        }
    }

    private void LogInfo(string code, string message) =>
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, code, message));

    private void LogWarn(string code, string message) =>
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, code, message));

    private void LogError(string code, string message) =>
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Error, Category, code, message));

    private void ReportFault(FaultSeverity severity, string componentId, string operation, ErrorInfo error) =>
        _faults?.Report(new FaultEvent(
            Guid.NewGuid(),
            _clock.UtcNow,
            severity,
            componentId,
            operation,
            error,
            UserVisible: false,
            UserMessage: error.Message,
            TraceId: Guid.Empty));
}
