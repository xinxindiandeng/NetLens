namespace NetLens.Modules.Rules;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>规则模块装配入口（最小实现：内存规则存储、断点管理、UDP/TCP 发送器；重写引擎/脚本宿主/改包为规划项）。</summary>
public sealed class RulesModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "rules",
        "规则模块（规则存储 / 断点 / 发送器）",
        "NetLens.Modules.Rules",
        Required: false,
        ModuleLoadTrigger.OnFeatureUse,
        SizeBudgetKB: 430);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}
