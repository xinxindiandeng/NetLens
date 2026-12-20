namespace NetLens.Kernel.Contracts;

/// <summary>模块加载器契约（JIT 走 ALC；AOT 走静态描述符表）。</summary>
public interface IModuleLoader
{
    /// <summary>发现可用模块描述符。</summary>
    IEnumerable<IModuleDescriptor> Discover();

    /// <summary>加载模块实例；不存在或宿主不支持时返回 <c>null</c>。</summary>
    ValueTask<IModule?> LoadAsync(IModuleDescriptor descriptor, CancellationToken ct);
}
