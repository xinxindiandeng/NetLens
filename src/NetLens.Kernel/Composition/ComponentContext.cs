namespace NetLens.Kernel.Composition;

/// <summary>组件工厂上下文：用于在构造时解析依赖。</summary>
public sealed class ComponentContext
{
    private readonly ComponentGraph _graph;

    internal ComponentContext(ComponentGraph graph)
    {
        _graph = graph;
    }

    /// <summary>解析依赖组件。</summary>
    public T Get<T>() where T : notnull => _graph.Get<T>();

    /// <summary>尝试解析依赖组件。</summary>
    public T? TryGet<T>() where T : class => _graph.TryGet<T>();
}
