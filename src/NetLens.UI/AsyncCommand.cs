namespace NetLens.UI;

using System.Windows.Input;

/// <summary>手写异步命令（ADR-0001）：执行期间禁用自身（<see cref="CanExecute"/> 为 <c>false</c>），防止按钮重复触发并发操作。</summary>
public sealed class AsyncCommand : ICommand
{
    private readonly Func<Task> _execute;
    private readonly Func<bool>? _canExecute;
    private bool _running;

    /// <summary>构造异步命令。</summary>
    /// <param name="execute">命令动作（应自行把可预期失败转为状态文本，避免异常从 async void 冒出）。</param>
    /// <param name="canExecute">可选额外可用性判断。</param>
    public AsyncCommand(Func<Task> execute, Func<bool>? canExecute = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = execute;
        _canExecute = canExecute;
    }

    /// <summary>命令可用性变化通知（执行开始/结束时触发）。</summary>
    public event EventHandler? CanExecuteChanged;

    /// <summary>当前是否正在执行。</summary>
    public bool IsRunning => _running;

    /// <summary>外部条件变化时通知可用性（如抓包环境加载完成）。</summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => !_running && (_canExecute?.Invoke() ?? true);

    /// <inheritdoc />
    public async void Execute(object? parameter)
    {
        if (CanExecute(parameter))
        {
            await ExecuteAsync().ConfigureAwait(true);
        }
    }

    /// <summary>以可等待方式执行（ViewModel 测试或代码内复用）。</summary>
    public async Task ExecuteAsync()
    {
        if (!CanExecute(null))
        {
            return;
        }

        _running = true;
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            await _execute().ConfigureAwait(true);
        }
        finally
        {
            _running = false;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
