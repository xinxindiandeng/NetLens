namespace NetLens.Kernel.Composition;

/// <summary>会话级作用域：Scoped 组件在作用域内唯一，释放时逆序释放。</summary>
public sealed class ComponentScope : IDisposable
{
    private readonly ComponentGraph _graph;
    private readonly Dictionary<Type, object> _scoped = [];
    private bool _disposed;

    internal ComponentScope(ComponentGraph graph)
    {
        _graph = graph;
    }

    /// <summary>所属组件图。</summary>
    public ComponentGraph Graph => _graph;

    /// <summary>在作用域内解析组件。</summary>
    public T Get<T>() where T : notnull
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return (T)_graph.ResolveRoot(typeof(T), _scoped);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var values = _scoped.Values.ToList();
        _scoped.Clear();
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
}
