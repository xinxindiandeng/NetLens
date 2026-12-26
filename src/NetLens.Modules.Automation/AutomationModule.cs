namespace NetLens.Modules.Automation;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>
/// 自动化模块（M21）装配入口：可选懒加载。落地 WebHook 回调分发、转发器有界队列与并发/熔断、
/// 自动化互斥门、每秒配额与规则存储；流量自动命中转发（与抓包/代理管线联动）与 Filtering 同源匹配仍为后续。
/// </summary>
public sealed class AutomationModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "automation",
        "自动化模块（WebHook / 转发器）",
        "NetLens.Modules.Automation",
        Required: false,
        ModuleLoadTrigger.OnFeatureUse,
        SizeBudgetKB: 140);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}
