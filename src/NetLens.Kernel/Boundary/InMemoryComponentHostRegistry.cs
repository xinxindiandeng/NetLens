namespace NetLens.Kernel.Boundary;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>
/// 组件宿主注册表最小实现（主文档 §3.7.1）：显式登记描述符与宿主工厂（无反射扫描）。
/// 说明：当前组合根未登记 Worker/Helper 组件，因此 <see cref="Components"/> 为空；
/// 组件宿主实现（WorkerHostSupervisor 等）属于后续批次，查询未登记宿主时返回 <c>host.component_not_found</c>。
/// </summary>
public sealed class InMemoryComponentHostRegistry : IComponentHostRegistry
{
    private readonly object _sync = new();
    private readonly List<HostedComponentDescriptor> _components = [];
    private readonly Dictionary<string, HostedComponentDescriptor> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<IComponentHost>> _factories = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public IReadOnlyList<HostedComponentDescriptor> Components
    {
        get
        {
            lock (_sync)
            {
                return _components.ToArray();
            }
        }
    }

    /// <inheritdoc />
    public bool TryGet(string id, out HostedComponentDescriptor descriptor)
    {
        lock (_sync)
        {
            if (_byId.TryGetValue(id ?? string.Empty, out var found))
            {
                descriptor = found;
                return true;
            }
        }

        descriptor = null!;
        return false;
    }

    /// <inheritdoc />
    public IComponentHost GetHost(string id)
    {
        Func<IComponentHost>? factory;
        lock (_sync)
        {
            _factories.TryGetValue(id ?? string.Empty, out factory);
        }

        if (factory is null)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.NotFound,
                "host.component_not_found",
                $"未登记的组件宿主：{id}。"));
        }

        return factory();
    }

    /// <inheritdoc />
    public void Register(HostedComponentDescriptor descriptor, Func<IComponentHost> factory)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(factory);
        lock (_sync)
        {
            if (_byId.ContainsKey(descriptor.Id))
            {
                throw new NetLensException(new ErrorInfo(
                    ErrorKind.Validation,
                    "host.component_duplicate",
                    $"组件 {descriptor.Id} 已登记，禁止重复登记。"));
            }

            _byId[descriptor.Id] = descriptor;
            _components.Add(descriptor);
            _factories[descriptor.Id] = factory;
        }
    }
}
