namespace NetLens.Modules.Plugins;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>
/// 插件模块（M15）装配入口：可选懒加载。已落地清单发现与校验、权限门控与授权持久化、
/// 声明式扩展点加载、进程内 DotNet 可卸载加载（<see cref="PluginLoadContext"/>）与 LIFO 卸载回滚、
/// 失败计数自动禁用；进程外宿主、格式中心 / 分析器表 / 数据访问门禁仍为后续。
/// </summary>
public sealed class PluginsModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "plugins",
        "插件模块（发现 / 权限 / 装载器 / 扩展点注册）",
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
