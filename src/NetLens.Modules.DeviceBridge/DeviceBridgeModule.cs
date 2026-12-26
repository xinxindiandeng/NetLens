namespace NetLens.Modules.DeviceBridge;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>
/// 设备桥模块（M11）装配入口：可选懒加载。当前落地局域网端点选择与配对服务
/// （<see cref="DevicePairingService"/>）；ADB 代理、证书门户与设备注册表为后续。
/// </summary>
public sealed class DeviceBridgeModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "device-bridge",
        "设备桥（配对 / 局域网端点 / 设备吊销）",
        "NetLens.Modules.DeviceBridge",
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
