namespace NetLens.Modules.Capture;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>抓包模块装配入口：声明描述符，源工厂由组合根显式注册。</summary>
public sealed class CaptureModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "capture",
        "抓包模块",
        "NetLens.Modules.Capture",
        Required: true,
        ModuleLoadTrigger.Startup,
        SizeBudgetKB: 430);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}
