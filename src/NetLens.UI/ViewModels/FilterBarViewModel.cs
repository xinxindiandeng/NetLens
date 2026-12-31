namespace NetLens.UI;

using System.Globalization;

/// <summary>
/// 查询行视图模型（原型 <c>.et-query</c> §29.15）：过滤表达式文本、快捷表达式 chips 选中态、结果计数，
/// 以及「查找 / 清空 / 点 chip」命令。表达式提交后经构造注入的回调交给工作台视图模型重算列表（只影响显示 CH22）。
/// </summary>
internal sealed class FilterBarViewModel : ObservableObject
{
    private readonly Func<string, Task> _apply;
    private string _expression = string.Empty;
    private string _error = string.Empty;
    private int _count;

    /// <summary>构造查询行视图模型。</summary>
    /// <param name="watermark">输入框占位符。</param>
    /// <param name="quickChips">快捷表达式（标签 / 表达式）。</param>
    /// <param name="apply">表达式提交回调（参数为去除首尾空白后的表达式；空串表示取消过滤）。</param>
    public FilterBarViewModel(string watermark, IReadOnlyList<(string Label, string Expr)> quickChips, Func<string, Task> apply)
    {
        ArgumentNullException.ThrowIfNull(quickChips);
        ArgumentNullException.ThrowIfNull(apply);
        Watermark = watermark ?? string.Empty;
        _apply = apply;
        Chips = [.. quickChips.Select(chip => new FilterChip(this, chip.Label, chip.Expr))];
        ApplyCommand = new AsyncCommand(ApplyAsync);
        ClearCommand = new AsyncCommand(ClearAsync);
    }

    /// <summary>输入框占位符。</summary>
    public string Watermark { get; }

    /// <summary>快捷表达式 chips。</summary>
    public IReadOnlyList<FilterChip> Chips { get; }

    /// <summary>「查找」/ 回车提交命令。</summary>
    public AsyncCommand ApplyCommand { get; }

    /// <summary>清空表达式并重新应用命令。</summary>
    public AsyncCommand ClearCommand { get; }

    /// <summary>过滤表达式输入文本（空表示不过滤）。</summary>
    public string Expression
    {
        get => _expression;
        set
        {
            var next = value ?? string.Empty;
            if (SetProperty(ref _expression, next))
            {
                OnPropertyChanged(nameof(HasExpression));
                RefreshChips();
            }
        }
    }

    /// <summary>是否有输入内容（决定清空按钮显隐）。</summary>
    public bool HasExpression => _expression.Length > 0;

    /// <summary>过滤后的条数。</summary>
    public int Count
    {
        get => _count;
        private set
        {
            if (SetProperty(ref _count, value))
            {
                OnPropertyChanged(nameof(CountText));
            }
        }
    }

    /// <summary>最近一次提交表达式的错误提示（成功或清空后为空）。</summary>
    public string Error => _error;

    /// <summary>计数文本（「共 N 条」；表达式应用失败时显示错误提示）。</summary>
    public string CountText => _error.Length > 0 ? _error : $"共 {_count.ToString(CultureInfo.InvariantCulture)} 条";

    /// <summary>回写最近一次提交表达式的错误提示（<c>null</c> 或空串表示清除）。</summary>
    /// <param name="error">错误提示文本。</param>
    public void SetError(string? error)
    {
        var next = error ?? string.Empty;
        if (string.Equals(_error, next, StringComparison.Ordinal))
        {
            return;
        }

        _error = next;
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(CountText));
    }

    /// <summary>更新计数文本（由工作台在每次刷新末尾调用）。</summary>
    /// <param name="count">条数。</param>
    public void SetCount(int count) => Count = count;

    /// <summary>提交当前表达式（去除首尾空白）。</summary>
    public async Task ApplyAsync()
    {
        await _apply(_expression.Trim()).ConfigureAwait(true);
    }

    private async Task ClearAsync()
    {
        if (_expression.Length == 0)
        {
            return;
        }

        Expression = string.Empty;
        await ApplyAsync().ConfigureAwait(true);
    }

    private async Task ToggleChipAsync(FilterChip chip)
    {
        Expression = IsChipOn(chip.Expr) ? string.Empty : chip.Expr;
        await ApplyAsync().ConfigureAwait(true);
    }

    private bool IsChipOn(string expr) => string.Equals(_expression.Trim(), expr, StringComparison.OrdinalIgnoreCase);

    private void RefreshChips()
    {
        foreach (var chip in Chips)
        {
            chip.IsOn = IsChipOn(chip.Expr);
        }
    }

    /// <summary>快捷表达式 chip：标签 + 表达式 + 选中态 + 点击切换命令。</summary>
    internal sealed class FilterChip : ObservableObject
    {
        private bool _isOn;

        internal FilterChip(FilterBarViewModel owner, string label, string expr)
        {
            Label = label;
            Expr = expr;
            ToggleCommand = new AsyncCommand(() => owner.ToggleChipAsync(this));
        }

        /// <summary>显示标签。</summary>
        public string Label { get; }

        /// <summary>表达式。</summary>
        public string Expr { get; }

        /// <summary>是否选中（表达式文本与自身一致）。</summary>
        public bool IsOn
        {
            get => _isOn;
            set => SetProperty(ref _isOn, value);
        }

        /// <summary>点击切换命令（选中时取消，否则写入并应用）。</summary>
        public AsyncCommand ToggleCommand { get; }
    }
}
