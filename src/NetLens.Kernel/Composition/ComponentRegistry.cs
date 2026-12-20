namespace NetLens.Kernel.Composition;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>轻量无反射 DI 容器（AOT 友好）：显式工厂注册，构造完成即有效。</summary>
public sealed class ComponentRegistry
{
    private readonly Dictionary<Type, Registration> _registrations = [];

    /// <summary>注册单例工厂。</summary>
    public ComponentRegistry AddSingleton<T>(Func<ComponentContext, T> factory) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(factory);
        return Add(typeof(T), ctx => factory(ctx), ServiceLifetime.Singleton);
    }

    /// <summary>注册单例实例。</summary>
    public ComponentRegistry AddSingleton<T>(T instance) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(instance);
        _registrations[typeof(T)] = new Registration(ServiceLifetime.Singleton, _ => instance);
        return this;
    }

    /// <summary>注册作用域工厂（会话级）。</summary>
    public ComponentRegistry AddScoped<T>(Func<ComponentContext, T> factory) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(factory);
        return Add(typeof(T), ctx => factory(ctx), ServiceLifetime.Scoped);
    }

    /// <summary>注册瞬态工厂（每次解析新建）。</summary>
    public ComponentRegistry AddTransient<T>(Func<ComponentContext, T> factory) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(factory);
        return Add(typeof(T), ctx => factory(ctx), ServiceLifetime.Transient);
    }

    /// <summary>构建组件图并冻结注册。</summary>
    public ComponentGraph Build()
    {
        var copy = new Dictionary<Type, Registration>(_registrations);
        return new ComponentGraph(copy);
    }

    private ComponentRegistry Add(Type type, Func<ComponentContext, object> factory, ServiceLifetime lifetime)
    {
        if (_registrations.ContainsKey(type))
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "kernel.composition.duplicate",
                $"组件 {type.Name} 已注册，禁止重复注册。"));
        }

        _registrations[type] = new Registration(lifetime, factory);
        return this;
    }
}
