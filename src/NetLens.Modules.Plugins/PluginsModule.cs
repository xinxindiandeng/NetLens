namespace NetLens.Modules.Plugins;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>
/// 插件模块（M15）装配入口：可选懒加载。当前只落地清单层骨架（发现 + 校验 + 兼容性判定），
/// 装载器（<c>PluginLoadContext</c> / 进程外宿主 / 声明式扩展点注册）与权限授权仍未实现。
/// </summary>
public sealed class PluginsModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "plugins",
        "插件模块（清单发现与校验骨架）",
        "NetLens.Modules.Plugins",
        Required: false,
        ModuleLoadTrigger.OnFeatureUse,
        SizeBudgetKB: 170);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}
