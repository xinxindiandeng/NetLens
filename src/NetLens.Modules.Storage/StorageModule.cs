namespace NetLens.Modules.Storage;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>存储模块装配入口。</summary>
public sealed class StorageModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "storage",
        "存储模块",
        "NetLens.Modules.Storage",
        Required: true,
        ModuleLoadTrigger.Startup,
        SizeBudgetKB: 280);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}
