namespace NetLens.Kernel.Boundary;

/// <summary>组件清单与解析（主文档 §3.7.1）。</summary>
public interface IComponentHostRegistry
{
    /// <summary>已登记的组件描述符。</summary>
    IReadOnlyList<HostedComponentDescriptor> Components { get; }

    /// <summary>按 ID 尝试获取描述符。</summary>
    /// <param name="id">组件 ID。</param>
    /// <param name="descriptor">描述符。</param>
    bool TryGet(string id, out HostedComponentDescriptor descriptor);

    /// <summary>获取组件宿主实例。</summary>
    /// <param name="id">组件 ID。</param>
    IComponentHost GetHost(string id);

    /// <summary>登记组件描述符与宿主工厂（显式注册，无反射扫描）。</summary>
    /// <param name="descriptor">描述符。</param>
    /// <param name="factory">宿主工厂。</param>
    void Register(HostedComponentDescriptor descriptor, Func<IComponentHost> factory);
}
