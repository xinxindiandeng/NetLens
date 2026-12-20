namespace NetLens.Modules.Flows;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>流模块装配入口。</summary>
public sealed class FlowsModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "flows",
        "流/会话模块",
        "NetLens.Modules.Flows",
        Required: true,
        ModuleLoadTrigger.Startup,
        SizeBudgetKB: 250);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}
