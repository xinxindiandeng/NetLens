namespace NetLens.UI;

using System.ComponentModel;

/// <summary>
/// 绑定作用域（MVVM §30.2）：视图把手写控件与视图模型属性变化的订阅登记进来，
/// 窗口 / 页面关闭时一次性释放——单例视图模型不会留住已关闭窗口的控件树。
/// </summary>
internal sealed class BindingScope : IDisposable
{
    private readonly List<IDisposable> _subscriptions = [];
    private bool _disposed;

    /// <summary>订阅单个属性：立即应用一次，之后属性变化时再次应用。</summary>
    /// <param name="source">通知源（视图模型 / 子视图模型）。</param>
    /// <param name="propertyName">属性名（<see cref="INotifyPropertyChanged.PropertyChanged"/> 的参数）。</param>
    /// <param name="apply">把属性值写入控件的动作。</param>
    public BindingScope Watch(INotifyPropertyChanged source, string propertyName, Action apply)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(propertyName);
        ArgumentNullException.ThrowIfNull(apply);
        if (_disposed)
        {
            return this;
        }

        PropertyChangedEventHandler handler = (_, e) =>
        {
            if (e.PropertyName is null || string.Equals(e.PropertyName, propertyName, StringComparison.Ordinal))
            {
                apply();
            }
        };
        source.PropertyChanged += handler;
        _subscriptions.Add(new Unsubscriber(() => source.PropertyChanged -= handler));
        apply();
        return this;
    }

    /// <summary>订阅全部属性变化：立即以 <c>null</c> 应用一次，之后每次变化带属性名回调。</summary>
    /// <param name="source">通知源。</param>
    /// <param name="apply">属性变化处理（参数为属性名）。</param>
    public BindingScope WatchAll(INotifyPropertyChanged source, Action<string?> apply)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(apply);
        if (_disposed)
        {
            return this;
        }

        PropertyChangedEventHandler handler = (_, e) => apply(e.PropertyName);
        source.PropertyChanged += handler;
        _subscriptions.Add(new Unsubscriber(() => source.PropertyChanged -= handler));
        apply(null);
        return this;
    }

    /// <summary>登记外部释放动作（事件订阅、集合订阅等）。</summary>
    /// <param name="action">释放动作。</param>
    public BindingScope Add(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!_disposed)
        {
            _subscriptions.Add(new Unsubscriber(action));
        }

        return this;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        for (var i = _subscriptions.Count - 1; i >= 0; i--)
        {
            _subscriptions[i].Dispose();
        }

        _subscriptions.Clear();
    }

    private sealed class Unsubscriber(Action action) : IDisposable
    {
        private Action? _action = action;

        public void Dispose()
        {
            _action?.Invoke();
            _action = null;
        }
    }
}
