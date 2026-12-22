namespace NetLens.Modules.Realtime;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>实时媒体模块装配入口：声明描述符，会话存储与密钥来源由组合根显式注册。</summary>
public sealed class RealtimeModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "realtime",
        "实时媒体模块（WebRTC/RTP 会话与密钥来源）",
        "NetLens.Modules.Realtime",
        Required: false,
        ModuleLoadTrigger.OnFeatureUse,
        SizeBudgetKB: 240);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}
