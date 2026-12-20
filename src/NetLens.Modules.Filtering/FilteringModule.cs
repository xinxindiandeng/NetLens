namespace NetLens.Modules.Filtering;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>过滤模块装配入口：声明描述符并创建默认字段注册表。</summary>
public sealed class FilteringModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "filtering",
        "过滤模块",
        "NetLens.Modules.Filtering",
        Required: true,
        ModuleLoadTrigger.Startup,
        SizeBudgetKB: 220);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <summary>创建注册了全部内置字段的字段注册表。</summary>
    public static FilterFieldRegistry CreateDefaultFieldRegistry()
    {
        var registry = new FilterFieldRegistry();
        BuiltInFilterFields.RegisterAll(registry);
        return registry;
    }
}
