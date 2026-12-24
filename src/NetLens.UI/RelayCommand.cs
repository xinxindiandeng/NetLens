namespace NetLens.UI;

using System.Windows.Input;

/// <summary>
/// 手写同步命令（ADR-0001）：用于选择器里的即时动作（全选/清空/切换选项/确认），
/// 不涉及异步 I/O；异步操作仍用 <see cref="AsyncCommand"/> 防重入。
/// </summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;

    /// <summary>构造同步命令。</summary>
    /// <param name="execute">命令动作（应自行处理可预期失败，不抛异常）。</param>
    /// <param name="canExecute">可选可用性判断。</param>
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = execute;
        _canExecute = canExecute;
    }

    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged;

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;

    /// <inheritdoc />
    public void Execute(object? parameter)
    {
        if (CanExecute(parameter))
        {
            _execute();
        }
    }

    /// <summary>外部条件变化时通知可用性。</summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// 带类型参数的手写同步命令（ADR-0001）：如候选列表行点击
/// <c>ToggleSelectCommand(AppCandidateVm)</c> / <c>SelectWindowCommand(AppCandidateVm)</c>。
/// 参数类型不匹配时按 <c>default</c> 处理并由命令动作忽略（不抛异常）。
/// </summary>
/// <typeparam name="T">命令参数类型。</typeparam>
public sealed class RelayCommand<T> : ICommand
{
    private readonly Action<T?> _execute;
    private readonly Func<T?, bool>? _canExecute;

    /// <summary>构造带参数的同步命令。</summary>
    /// <param name="execute">命令动作。</param>
    /// <param name="canExecute">可选可用性判断。</param>
    public RelayCommand(Action<T?> execute, Func<T?, bool>? canExecute = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = execute;
        _canExecute = canExecute;
    }

    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged;

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => _canExecute?.Invoke(AsParameter(parameter)) ?? true;

    /// <inheritdoc />
    public void Execute(object? parameter)
    {
        var value = AsParameter(parameter);
        if (_canExecute?.Invoke(value) ?? true)
        {
            _execute(value);
        }
    }

    /// <summary>外部条件变化时通知可用性。</summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);

    private static T? AsParameter(object? parameter) => parameter is T value ? value : default;
}
