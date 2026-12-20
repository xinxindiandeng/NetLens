namespace NetLens.Kernel.Contracts;

/// <summary>类型化事件总线契约（订阅者异常隔离，订阅可解除）。</summary>
public interface IEventBus
{
    /// <summary>订阅事件；返回的 <see cref="IDisposable"/> 释放即退订。</summary>
    IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, ValueTask> handler, EventBusOptions? options = null);

    /// <summary>发布事件；单个订阅者异常不影响其他订阅者。</summary>
    ValueTask PublishAsync<TEvent>(TEvent evt, CancellationToken ct = default);
}
