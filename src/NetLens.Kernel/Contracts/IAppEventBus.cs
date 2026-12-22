namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Errors;

/// <summary>
/// 应用事件总线（面向 UI / 宿主投影，与内核 <see cref="IEventBus"/> 独立）：只承载应用层对外事件
/// （备注变更、包追加、抓包状态等），订阅者异常隔离与连续失败退订沿用内核事件总线语义。
/// </summary>
public interface IAppEventBus
{
    /// <summary>订阅应用事件；返回的 <see cref="IDisposable"/> 释放即退订。</summary>
    /// <typeparam name="TAppEvent">应用事件类型。</typeparam>
    /// <param name="handler">处理器。</param>
    /// <param name="options">总线选项（缺省用实现默认）。</param>
    IDisposable Subscribe<TAppEvent>(Func<TAppEvent, CancellationToken, ValueTask> handler, EventBusOptions? options = null);

    /// <summary>发布应用事件；单个订阅者异常不影响其他订阅者。</summary>
    /// <typeparam name="TAppEvent">应用事件类型。</typeparam>
    /// <param name="evt">事件实例。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask PublishAsync<TAppEvent>(TAppEvent evt, CancellationToken ct = default);
}

/// <summary>应用事件总线默认实现：独立于内核事件总线的类型化分发实例（订阅者连续失败记 <c>SCH-2002</c> 并退订）。</summary>
public sealed class TypedAppEventBus : IAppEventBus
{
    private readonly TypedEventBus _inner;

    /// <summary>构造应用事件总线。</summary>
    /// <param name="options">总线选项。</param>
    /// <param name="log">日志接收器。</param>
    public TypedAppEventBus(EventBusOptions? options = null, ILogSink? log = null) =>
        _inner = new TypedEventBus(options, log);

    /// <inheritdoc />
    public IDisposable Subscribe<TAppEvent>(Func<TAppEvent, CancellationToken, ValueTask> handler, EventBusOptions? options = null) =>
        _inner.Subscribe(handler, options);

    /// <inheritdoc />
    public ValueTask PublishAsync<TAppEvent>(TAppEvent evt, CancellationToken ct = default) =>
        _inner.PublishAsync(evt, ct);
}
