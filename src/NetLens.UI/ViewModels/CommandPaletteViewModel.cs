namespace NetLens.UI;

using System.Windows.Input;
using NetLens.UI.Services;

/// <summary>命令面板条目（原型 <c>cmdkCommands</c>：分组 / id / 标题 / 说明 / 图标 / 关键字 / 命令）。</summary>
/// <param name="Group">分组名（跳转页面 / 打开面板 / 常用动作 / 最近使用）。</param>
/// <param name="Id">唯一 id（最近使用按 id 记录）。</param>
/// <param name="Label">标题。</param>
/// <param name="Hint">说明。</param>
/// <param name="Icon">图标名。</param>
/// <param name="Keywords">检索关键字（英文别名）。</param>
/// <param name="Command">执行命令。</param>
internal sealed record PaletteItem(string Group, string Id, string Label, string Hint, string Icon, string Keywords, ICommand Command);

/// <summary>
/// 命令面板视图模型（原型 <c>renderCmdk</c> §29.14）：Ctrl+K 打开的浮层，统一入口跳转页面 / 打开面板 / 执行常用动作。
/// 负责打开关闭、查询过滤与相关度排序（标题前缀 &gt; 包含 &gt; 关键字 &gt; 说明）、选中项移动与执行、最近使用记录（最多 5 条，跨重启保留）。
/// 视图 <see cref="CommandPalette"/> 只绑定 <see cref="IsOpen"/> / <see cref="Query"/> / <see cref="Items"/> / <see cref="SelectedIndex"/> 并转发键盘事件。
/// </summary>
internal sealed class CommandPaletteViewModel : ObservableObject
{
    private const int RecentLimit = 5;

    private readonly IReadOnlyList<PaletteItem> _commands;
    private readonly ICommandRecentStore _store;
    private readonly List<string> _recent;
    private bool _isOpen;
    private string _query = string.Empty;
    private int _selectedIndex;
    private List<PaletteItem> _items = [];

    /// <summary>构造命令面板视图模型。</summary>
    /// <param name="commands">全部命令（页面 + 面板 + 常用动作）。</param>
    /// <param name="store">最近使用记录存储。</param>
    public CommandPaletteViewModel(IReadOnlyList<PaletteItem> commands, ICommandRecentStore store)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(store);
        _commands = commands;
        _store = store;
        _recent = [.. store.Load()];
        OpenCommand = new RelayCommand(Open);
        CloseCommand = new RelayCommand(Close);
        MoveNextCommand = new RelayCommand(MoveNext);
        MovePreviousCommand = new RelayCommand(MovePrevious);
        ExecuteSelectedCommand = new RelayCommand(ExecuteSelected);
        Refresh();
    }

    /// <summary>是否打开。</summary>
    public bool IsOpen
    {
        get => _isOpen;
        private set => SetProperty(ref _isOpen, value);
    }

    /// <summary>查询文本（变化时重置选中项并重算列表）。</summary>
    public string Query
    {
        get => _query;
        set
        {
            if (SetProperty(ref _query, value ?? string.Empty))
            {
                _selectedIndex = 0;
                Refresh();
            }
        }
    }

    /// <summary>过滤后的条目（空查询时最近使用置顶）。</summary>
    public IReadOnlyList<PaletteItem> Items => _items;

    /// <summary>当前选中项下标。</summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        private set
        {
            if (SetProperty(ref _selectedIndex, value))
            {
                OnPropertyChanged(nameof(SelectedItem));
            }
        }
    }

    /// <summary>当前选中项（无结果时为 <c>null</c>）。</summary>
    public PaletteItem? SelectedItem => _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null;

    /// <summary>结果条数文本（「N 项」）。</summary>
    public string CountText => $"{_items.Count} 项";

    /// <summary>无结果提示（「没有匹配「…」的命令」）。</summary>
    public string EmptyText => $"没有匹配「{_query.Trim()}」的命令";

    /// <summary>是否有结果。</summary>
    public bool HasItems => _items.Count > 0;

    /// <summary>最近使用（最近执行的排最前）。</summary>
    public IReadOnlyList<string> Recent => _recent;

    /// <summary>打开命令。</summary>
    public RelayCommand OpenCommand { get; }

    /// <summary>关闭命令。</summary>
    public RelayCommand CloseCommand { get; }

    /// <summary>下移选中项命令。</summary>
    public RelayCommand MoveNextCommand { get; }

    /// <summary>上移选中项命令。</summary>
    public RelayCommand MovePreviousCommand { get; }

    /// <summary>执行当前选中项命令。</summary>
    public RelayCommand ExecuteSelectedCommand { get; }

    /// <summary>打开面板：清空查询、重置选中并让最近使用置顶（视图据 <see cref="IsOpen"/> 聚焦输入框）。</summary>
    public void Open()
    {
        if (_isOpen)
        {
            return;
        }

        _query = string.Empty;
        OnPropertyChanged(nameof(Query));
        _selectedIndex = 0;
        Refresh();
        IsOpen = true;
    }

    /// <summary>关闭面板。</summary>
    public void Close()
    {
        if (!_isOpen)
        {
            return;
        }

        IsOpen = false;
    }

    /// <summary>下移选中项（循环）。</summary>
    public void MoveNext()
    {
        if (_items.Count == 0)
        {
            return;
        }

        SelectedIndex = (_selectedIndex + 1) % _items.Count;
    }

    /// <summary>上移选中项（循环）。</summary>
    public void MovePrevious()
    {
        if (_items.Count == 0)
        {
            return;
        }

        SelectedIndex = (_selectedIndex - 1 + _items.Count) % _items.Count;
    }

    /// <summary>执行当前选中项。</summary>
    public void ExecuteSelected()
    {
        if (SelectedItem is { } item)
        {
            Execute(item);
        }
    }

    /// <summary>执行指定条目：记入最近使用、关闭面板、执行命令。</summary>
    /// <param name="item">条目。</param>
    public void Execute(PaletteItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Remember(item.Id);
        Close();
        if (item.Command.CanExecute(null))
        {
            item.Command.Execute(null);
        }
    }

    /// <summary>指针悬停选中指定下标（仅更新选中态，不执行）。</summary>
    /// <param name="index">条目下标。</param>
    public void Hover(int index)
    {
        if (index >= 0 && index < _items.Count && index != _selectedIndex)
        {
            SelectedIndex = index;
        }
    }

    private void Remember(string id)
    {
        _recent.Remove(id);
        _recent.Insert(0, id);
        while (_recent.Count > RecentLimit)
        {
            _recent.RemoveAt(_recent.Count - 1);
        }

        _store.Save(_recent);
        OnPropertyChanged(nameof(Recent));
    }

    private void Refresh()
    {
        var q = _query.Trim().ToLowerInvariant();
        if (q.Length > 0)
        {
            _items = _commands
                .Select((command, order) => (Command: command, Order: order, Score: Score(command, q)))
                .Where(entry => entry.Score < 3)
                .OrderBy(entry => entry.Score)
                .ThenBy(entry => entry.Order)
                .Select(entry => entry.Command)
                .ToList();
        }
        else
        {
            var recent = _recent
                .Select(id => _commands.FirstOrDefault(command => command.Id == id))
                .Where(command => command is not null)
                .Select(command => command! with { Group = "最近使用" })
                .ToList();
            var seen = recent.Select(command => command.Id).ToHashSet(StringComparer.Ordinal);
            _items = [.. recent, .. _commands.Where(command => !seen.Contains(command.Id))];
        }

        if (_selectedIndex >= _items.Count)
        {
            _selectedIndex = Math.Max(0, _items.Count - 1);
        }

        OnPropertyChanged(nameof(Items));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(SelectedIndex));
        OnPropertyChanged(nameof(SelectedItem));
    }

    private static int Score(PaletteItem command, string q)
    {
        var label = command.Label.ToLowerInvariant();
        if (label.StartsWith(q, StringComparison.Ordinal))
        {
            return 0;
        }

        if (label.Contains(q, StringComparison.Ordinal))
        {
            return 1;
        }

        if (command.Keywords.Contains(q, StringComparison.Ordinal))
        {
            return 2;
        }

        var haystack = $"{command.Label} {command.Hint} {command.Keywords}".ToLowerInvariant();
        return haystack.Contains(q, StringComparison.Ordinal) ? 2 : 3;
    }
}
