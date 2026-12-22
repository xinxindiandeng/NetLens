namespace NetLens.Modules.Update;

using NetLens.Kernel.Boundary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 热插拔协调最小实现（主文档 §19 骨架）：列出已登记组件的运行态与版本，预检/切换/回滚如实返回
/// <see cref="ErrorKind.Unsupported"/>（可回收 ALC 模块、Worker 双版本并行与数据快照切换尚未实现），不伪造切换成功。
/// </summary>
public sealed class BasicHotSwapCoordinator : IHotSwapCoordinator
{
    private const string Reason = "热插拔切换未实现：当前构建未接入可回收 ALC 模块、Worker 双版本并行或数据快照原子切换。";

    private readonly IComponentHostRegistry _hosts;
    private readonly IModuleRegistry _modules;
    private readonly IClock _clock;

    /// <summary>创建热插拔协调器。</summary>
    /// <param name="hosts">组件宿主登记表。</param>
    /// <param name="modules">模块注册表。</param>
    /// <param name="clock">时钟（可选）。</param>
    public BasicHotSwapCoordinator(IComponentHostRegistry hosts, IModuleRegistry modules, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        ArgumentNullException.ThrowIfNull(modules);
        _hosts = hosts;
        _modules = modules;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <inheritdoc />
    public IReadOnlyList<ComponentRuntimeInfo> Snapshot()
    {
        var result = new List<ComponentRuntimeInfo>();
        foreach (var descriptor in _hosts.Components)
        {
            ComponentState state;
            try
            {
                state = _hosts.GetHost(descriptor.Id).State;
            }
            catch (Exception ex) when (ex is InvalidOperationException or NetLensException or KeyNotFoundException)
            {
                state = ComponentState.NotStarted;
            }

            result.Add(new ComponentRuntimeInfo(
                descriptor.Id,
                descriptor.DisplayName,
                MapKind(descriptor.Kind),
                ResolveVersion(descriptor),
                null,
                HotSwapMode.None,
                state,
                false,
                Reason,
                0,
                null,
                null));
        }

        return result;
    }

    /// <inheritdoc />
    public Task<HotSwapPreflight> PreflightAsync(HotSwapRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(request.ComponentId))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "update.hotswap_invalid_component", "组件 ID 不能为空。"));
        }

        var blockers = new List<UpdateBlocker>();
        if (!_hosts.TryGet(request.ComponentId, out _))
        {
            blockers.Add(new UpdateBlocker("update.component_not_found", UpdateBlockerSeverity.Blocker, $"组件不存在或未登记：{request.ComponentId}。", request.ComponentId));
        }

        blockers.Add(new UpdateBlocker("update.hotswap_unsupported", UpdateBlockerSeverity.Blocker, Reason, request.ComponentId));
        return Task.FromResult(new HotSwapPreflight(
            request.ComponentId,
            false,
            HotSwapMode.None,
            blockers,
            0,
            true,
            "待接入热插拔策略与组件宿主后重试。"));
    }

    /// <inheritdoc />
    public Task<HotSwapResult> SwapAsync(HotSwapRequest request, IProgress<HotSwapProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        _ = progress;
        _ = _clock;
        return Task.FromResult(new HotSwapResult(
            false,
            request.ComponentId,
            null,
            request.TargetVersion,
            HotSwapStage.Failed,
            false,
            TimeSpan.Zero,
            [],
            new ErrorInfo(ErrorKind.Unsupported, "update.hotswap_unsupported", Reason)));
    }

    /// <inheritdoc />
    public Task<bool> RollbackAsync(string componentId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(componentId);
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(false);
    }

    private string ResolveVersion(HostedComponentDescriptor descriptor)
    {
        var module = _modules.Descriptors.FirstOrDefault(candidate => string.Equals(candidate.Id, descriptor.Id, StringComparison.Ordinal));
        if (module is null)
        {
            return "unknown";
        }

        var assembly = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(candidate => string.Equals(candidate.GetName().Name, module.AssemblyName, StringComparison.Ordinal));
        return assembly?.GetName().Version?.ToString() ?? "unknown";
    }

    private static UpdateComponentKind MapKind(HostedComponentKind kind) => kind switch
    {
        HostedComponentKind.Worker => UpdateComponentKind.Worker,
        HostedComponentKind.PrivilegedHelper => UpdateComponentKind.Helper,
        HostedComponentKind.PluginHost => UpdateComponentKind.Plugin,
        _ => UpdateComponentKind.Module,
    };
}
