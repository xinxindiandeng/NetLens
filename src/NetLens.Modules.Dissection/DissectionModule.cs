namespace NetLens.Modules.Dissection;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>解析模块装配入口：只声明描述符与内置解析器清单，不含业务逻辑。</summary>
public sealed class DissectionModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "dissection",
        "解析模块",
        "NetLens.Modules.Dissection",
        Required: true,
        ModuleLoadTrigger.Startup,
        SizeBudgetKB: 600);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <summary>创建已注册全部内置解析器的注册表。</summary>
    public static DissectorRegistry CreateDefaultRegistry()
    {
        var registry = new DissectorRegistry();
        registry.Register(new EthernetDissector());
        registry.Register(new VlanDissector());
        registry.Register(new NullLoopbackDissector());
        registry.Register(new LinuxSllDissector());
        registry.Register(new Ipv4Dissector());
        registry.Register(new Ipv6Dissector());
        registry.Register(new ArpDissector());
        registry.Register(new IcmpDissector());
        registry.Register(new TcpDissector());
        registry.Register(new UdpDissector());
        registry.Register(new Http1Dissector());
        registry.Register(new TlsDissector());
        registry.Register(new Http2Dissector());
        registry.Register(new WebSocketDissector());
        registry.Register(new DnsDissector());
        registry.Register(new QuicDissector());
        registry.Register(new StunDissector());
        registry.Register(new TurnDissector());
        return registry;
    }
}
