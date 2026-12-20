namespace NetLens.Kernel.Composition;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>已构建的组件图：解析组件、检测循环依赖、管理单例释放。</summary>
public sealed class ComponentGraph : IDisposable
{
    [ThreadStatic]
    private static List<Type>? _activeChain;

    private readonly Dictionary<Type, Registration> _registrations;
    private readonly Dictionary<Type, object> _singletons = [];
    private readonly object _gate = new();
    private readonly ComponentContext _context;
    private bool _disposed;

    internal ComponentGraph(Dictionary<Type, Registration> registrations, ComponentGraph? parent = null)
    {
        _registrations = registrations;
        Parent = parent;
        _context = new ComponentContext(this);
    }

    /// <summary>父图（作用域子图使用）。</summary>
    public ComponentGraph? Parent { get; }

    /// <summary>解析组件；未注册或循环依赖时抛 <see cref="NetLensException"/>。</summary>
    public T Get<T>() where T : notnull
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return (T)ResolveRoot(typeof(T), null);
    }

    /// <summary>尝试解析组件；未注册返回 <c>null</c>。</summary>
    public T? TryGet<T>() where T : class
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Has<T>())
        {
            return null;
        }

        return Get<T>();
    }

    /// <summary>是否已注册组件。</summary>
    public bool Has<T>() => Has(typeof(T));

    internal bool Has(Type type) => _registrations.ContainsKey(type) || (Parent?.Has(type) ?? false);

    /// <summary>创建作用域子图。</summary>
    public ComponentScope CreateScope() => new(this);

    /// <summary>转为标准 <see cref="IServiceProvider"/>（供框架集成）。</summary>
    public IServiceProvider AsServiceProvider() => new GraphServiceProvider(this);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        List<object> values;
        lock (_gate)
        {
            values = [.. _singletons.Values];
            _singletons.Clear();
        }

        for (var i = values.Count - 1; i >= 0; i--)
        {
            switch (values[i])
            {
                case IAsyncDisposable asyncDisposable:
                    asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
                    break;
                case IDisposable disposable:
                    disposable.Dispose();
                    break;
            }
        }
    }

    internal object ResolveRoot(Type type, Dictionary<Type, object>? scope)
    {
        var owns = _activeChain is null;
        var chain = _activeChain ?? [];
        if (owns)
        {
            _activeChain = chain;
        }

        try
        {
            return Resolve(type, chain, scope);
        }
        finally
        {
            if (owns)
            {
                _activeChain = null;
            }
        }
    }

    internal object Resolve(Type type, List<Type> chain, Dictionary<Type, object>? scope)
    {
        if (chain.Contains(type))
        {
            var path = string.Join(" -> ", chain.Select(t => t.Name).Append(type.Name));
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Internal,
                "kernel.composition.cycle",
                $"检测到循环依赖：{path}"));
        }

        if (!_registrations.TryGetValue(type, out var registration))
        {
            if (Parent is not null)
            {
                return Parent.Resolve(type, chain, scope);
            }

            throw new NetLensException(new ErrorInfo(
                ErrorKind.NotFound,
                "kernel.composition.missing",
                $"组件 {type.Name} 未注册。"));
        }

        if (registration.Lifetime == ServiceLifetime.Scoped && scope is not null && scope.TryGetValue(type, out var scoped))
        {
            return scoped;
        }

        if (registration.Lifetime == ServiceLifetime.Singleton)
        {
            lock (_gate)
            {
                if (_singletons.TryGetValue(type, out var existing))
                {
                    return existing;
                }
            }
        }

        chain.Add(type);
        object instance;
        try
        {
            instance = registration.Factory(_context);
        }
        finally
        {
            chain.RemoveAt(chain.Count - 1);
        }

        if (registration.Lifetime == ServiceLifetime.Singleton)
        {
            lock (_gate)
            {
                if (_singletons.TryGetValue(type, out var existing))
                {
                    return existing;
                }

                _singletons[type] = instance;
            }
        }
        else if (registration.Lifetime == ServiceLifetime.Scoped && scope is not null)
        {
            scope[type] = instance;
        }

        return instance;
    }

    private sealed class GraphServiceProvider : IServiceProvider
    {
        private readonly ComponentGraph _graph;

        public GraphServiceProvider(ComponentGraph graph)
        {
            _graph = graph;
        }

        public object? GetService(Type serviceType)
        {
            if (!_graph.Has(serviceType))
            {
                return null;
            }

            return _graph.ResolveRoot(serviceType, null);
        }
    }
}
