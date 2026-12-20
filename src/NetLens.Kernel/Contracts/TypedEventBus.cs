namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Errors;

/// <summary>类型化事件总线：按事件类型分发，订阅者异常被隔离并计数，连续失败达阈值自动退订。</summary>
public sealed class TypedEventBus : IEventBus
{
    private readonly object _gate = new();
    private readonly Dictionary<Type, List<Subscription>> _subscriptions = new();
    private readonly EventBusOptions _options;
    private readonly ILogSink? _log;

    /// <summary>构造事件总线。</summary>
    public TypedEventBus(EventBusOptions? options = null, ILogSink? log = null)
    {
        _options = options ?? new EventBusOptions();
        _log = log;
    }

    /// <inheritdoc />
    public IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, ValueTask> handler, EventBusOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var subscription = new Subscription(this, typeof(TEvent), handler);
        lock (_gate)
        {
            if (!_subscriptions.TryGetValue(typeof(TEvent), out var list))
            {
                list = [];
                _subscriptions[typeof(TEvent)] = list;
            }

            list.Add(subscription);
        }

        return subscription;
    }

    /// <inheritdoc />
    public async ValueTask PublishAsync<TEvent>(TEvent evt, CancellationToken ct = default)
    {
        Subscription[] snapshot;
        lock (_gate)
        {
            if (!_subscriptions.TryGetValue(typeof(TEvent), out var list) || list.Count == 0)
            {
                return;
            }

            snapshot = [.. list];
        }

        foreach (var subscription in snapshot)
        {
            await DispatchAsync(subscription, evt, ct).ConfigureAwait(false);
        }
    }

    private async ValueTask DispatchAsync<TEvent>(Subscription subscription, TEvent evt, CancellationToken ct)
    {
        try
        {
            await subscription.InvokeAsync(evt, ct).ConfigureAwait(false);
            subscription.ConsecutiveFailures = 0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            subscription.ConsecutiveFailures++;
            if (subscription.ConsecutiveFailures >= _options.MaxConsecutiveHandlerFailures)
            {
                Remove(subscription);
                _log?.Write(new LogEntry(
                    DateTimeOffset.UtcNow,
                    LogLevel.Warn,
                    "NetLens.Kernel.Contracts.TypedEventBus",
                    "SCH-2002",
                    $"事件订阅者连续失败 {subscription.ConsecutiveFailures} 次，已自动退订。",
                    ex));
            }
        }
    }

    private void Remove(Subscription subscription)
    {
        lock (_gate)
        {
            if (_subscriptions.TryGetValue(subscription.EventType, out var list))
            {
                list.Remove(subscription);
            }
        }
    }

    private sealed class Subscription : IDisposable
    {
        private readonly TypedEventBus _owner;
        private readonly Delegate _handler;
        private int _disposed;

        public Subscription(TypedEventBus owner, Type eventType, Delegate handler)
        {
            _owner = owner;
            EventType = eventType;
            _handler = handler;
        }

        public Type EventType { get; }

        public int ConsecutiveFailures { get; set; }

        public ValueTask InvokeAsync<TEvent>(TEvent evt, CancellationToken ct) =>
            ((Func<TEvent, CancellationToken, ValueTask>)_handler)(evt, ct);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _owner.Remove(this);
            }
        }
    }
}
