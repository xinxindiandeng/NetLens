namespace NetLens.Kernel.Composition;

/// <summary>组件注册项（容器内部使用）。</summary>
internal sealed record Registration(ServiceLifetime Lifetime, Func<ComponentContext, object> Factory);
