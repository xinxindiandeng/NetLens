namespace NetLens.Modules.Remote;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>
/// 远程抓包模块（M12）装配入口：可选懒加载。落地远程源工厂（<see cref="RemoteSourceFactory"/>）、
/// rpcap 明文客户端（<see cref="RpcapClient"/>）与 Agent / SSH tshark 源类型声明；
/// Agent / SSH 真实传输尚未接入，打开时返回结构化 Unsupported 错误，不静默降级。
/// </summary>
public sealed class RemoteModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "remote",
        "远程抓包（Agent / SSH tshark / rpcap 源）",
        "NetLens.Modules.Remote",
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
