namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Capabilities;

/// <summary>模块注册表/懒加载契约。</summary>
public interface IModuleRegistry
{
    /// <summary>已登记的描述符。</summary>
    IReadOnlyList<IModuleDescriptor> Descriptors { get; }

    /// <summary>已加载模块 ID 集合。</summary>
    IReadOnlySet<string> Loaded { get; }

    /// <summary>确保模块已加载并初始化；宿主不支持或缺失返回 <c>null</c>。</summary>
    ValueTask<IModule?> EnsureLoadedAsync(string moduleId, CancellationToken ct);

    /// <summary>模块是否已加载。</summary>
    bool IsLoaded(string moduleId);

    /// <summary>按触发时机加载模块。</summary>
    ValueTask LoadByTriggerAsync(ModuleLoadTrigger trigger, object? triggerArg, CancellationToken ct);

    /// <summary>卸载模块。</summary>
    ValueTask UnloadAsync(string moduleId, CancellationToken ct);
}
