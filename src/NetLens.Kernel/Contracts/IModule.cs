namespace NetLens.Kernel.Contracts;

/// <summary>模块生命周期契约：只做注册与装配，无业务逻辑。</summary>
public interface IModule
{
    /// <summary>模块描述符。</summary>
    IModuleDescriptor Descriptor { get; }

    /// <summary>初始化：注册组件与契约实现。</summary>
    ValueTask InitializeAsync(ModuleContext context, CancellationToken ct);

    /// <summary>启动。</summary>
    ValueTask StartAsync(CancellationToken ct);

    /// <summary>停止。</summary>
    ValueTask StopAsync(CancellationToken ct);
}
