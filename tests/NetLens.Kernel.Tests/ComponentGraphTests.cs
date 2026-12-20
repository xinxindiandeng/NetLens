namespace NetLens.Kernel.Tests;

using NetLens.Kernel.Composition;
using NetLens.Kernel.Errors;
using Xunit;

public sealed class ComponentGraphTests
{
    private interface ICounter
    {
        int Next();
    }

    private sealed class Counter : ICounter
    {
        private int _value;

        public int Next() => ++_value;
    }

    [Fact]
    public void Singleton_ReturnsSameInstance()
    {
        var registry = new ComponentRegistry();
        registry.AddSingleton<ICounter>(_ => new Counter());
        using var graph = registry.Build();
        Assert.Same(graph.Get<ICounter>(), graph.Get<ICounter>());
    }

    [Fact]
    public void Transient_ReturnsNewInstanceEachTime()
    {
        var registry = new ComponentRegistry();
        registry.AddTransient<ICounter>(_ => new Counter());
        using var graph = registry.Build();
        Assert.NotSame(graph.Get<ICounter>(), graph.Get<ICounter>());
    }

    [Fact]
    public void DuplicateRegistration_Throws()
    {
        var registry = new ComponentRegistry();
        registry.AddSingleton<ICounter>(_ => new Counter());
        var ex = Assert.Throws<NetLensException>(() => registry.AddSingleton<ICounter>(_ => new Counter()));
        Assert.Equal("kernel.composition.duplicate", ex.Code);
    }

    [Fact]
    public void MissingComponent_Throws()
    {
        using var graph = new ComponentRegistry().Build();
        var ex = Assert.Throws<NetLensException>(() => graph.Get<ICounter>());
        Assert.Equal("kernel.composition.missing", ex.Code);
    }

    [Fact]
    public void Cycle_IsDetected()
    {
        var registry = new ComponentRegistry();
        registry.AddSingleton<ICycleA>(ctx => new CycleA(ctx.Get<ICycleB>()));
        registry.AddSingleton<ICycleB>(ctx => new CycleB(ctx.Get<ICycleA>()));
        using var graph = registry.Build();
        var ex = Assert.Throws<NetLensException>(() => graph.Get<ICycleA>());
        Assert.Equal("kernel.composition.cycle", ex.Code);
    }

    [Fact]
    public void Scope_CachesScopedComponentWithinScopeOnly()
    {
        var registry = new ComponentRegistry();
        registry.AddScoped<ICounter>(_ => new Counter());
        using var graph = registry.Build();
        using var scope1 = graph.CreateScope();
        using var scope2 = graph.CreateScope();
        Assert.Same(scope1.Get<ICounter>(), scope1.Get<ICounter>());
        Assert.NotSame(scope1.Get<ICounter>(), scope2.Get<ICounter>());
    }

    private interface ICycleA
    {
    }

    private interface ICycleB
    {
    }

    private sealed class CycleA : ICycleA
    {
        public CycleA(ICycleB b) => _ = b;
    }

    private sealed class CycleB : ICycleB
    {
        public CycleB(ICycleA a) => _ = a;
    }
}
