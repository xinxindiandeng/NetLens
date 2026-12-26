namespace NetLens.Modules.Scripts;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>
/// 脚本宿主模块（M17）装配入口：可选懒加载。当前落地脚本引擎（按语言路由宿主、默认 1 秒超时、
/// 超时 / 异常转为失败结果不抛异常）与 C# / Python / JavaScript 宿主骨架（编译返回未接入原因）；
/// Roslyn / Python / Jint 运行时依赖留待后续批次。
/// </summary>
public sealed class ScriptsModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "scripts",
        "脚本宿主（C# / Python / JavaScript 脚本规则动作）",
        "NetLens.Modules.Scripts",
        Required: false,
        ModuleLoadTrigger.OnFeatureUse,
        SizeBudgetKB: 60);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}
