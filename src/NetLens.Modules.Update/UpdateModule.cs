namespace NetLens.Modules.Update;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>更新与热插拔模块装配入口：声明描述符，契约实现由组合根显式注册。</summary>
public sealed class UpdateModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "update",
        "更新与热插拔模块（版本源 / 计划 / 暂存 / 应用 / 热插拔）",
        "NetLens.Modules.Update",
        Required: false,
        ModuleLoadTrigger.OnFeatureUse,
        SizeBudgetKB: 520);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}
