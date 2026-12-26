namespace NetLens.Modules.Tunnel;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>隧道模块（M10）装配入口：可选懒加载。当前落地帧编解码、虚拟 DNS、MSS 钳制与内存网关；QUIC/TUN 与系统重定向为后续。</summary>
public sealed class TunnelModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "tunnel",
        "移动端隧道（帧编解码 / 虚拟 DNS / MSS 钳制 / 网关）",
        "NetLens.Modules.Tunnel",
        Required: false,
        ModuleLoadTrigger.OnFeatureUse,
        SizeBudgetKB: 180);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}
