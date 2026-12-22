namespace NetLens.Modules.Proxy;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>代理模块装配入口（最小实现：HTTP 代理 / CA / 系统代理占位；TLS 解密与 SOCKS5 为规划项）。</summary>
public sealed class ProxyModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "proxy",
        "代理模块（HTTP 转发 / CA）",
        "NetLens.Modules.Proxy",
        Required: false,
        ModuleLoadTrigger.OnFeatureUse,
        SizeBudgetKB: 350);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}
