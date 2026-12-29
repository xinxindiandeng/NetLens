namespace NetLens.UI;

using System.Globalization;

/// <summary>
/// 分页脚视图模型（原型 <c>.et-foot .et-pager</c> §29.15）：总条数 / 当前页 / 页码按钮（只保留 1、当前页 ±1 与末页，中间省略号）。
/// 视图 <see cref="PagerBar"/> 只按 <see cref="Buttons"/> 渲染；翻页后经 <see cref="PageChanged"/> 通知工作台重算当前页行。
/// </summary>
internal sealed class PagerViewModel : ObservableObject
{
    private readonly int _pageSize;
    private int _total;
    private int _page = 1;

    /// <summary>构造分页脚视图模型。</summary>
    /// <param name="pageSize">每页条数（缺省 200）。</param>
    public PagerViewModel(int pageSize = 200)
    {
        _pageSize = Math.Max(1, pageSize);
        PreviousCommand = new RelayCommand(() => MoveTo(_page - 1), () => _page > 1);
        NextCommand = new RelayCommand(() => MoveTo(_page + 1), () => _page < PageCount);
        Rebuild();
    }

    /// <summary>翻页事件（参数为目标页码，从 1 开始）。</summary>
    public event Action<int>? PageChanged;

    /// <summary>每页条数。</summary>
    public int PageSize => _pageSize;

    /// <summary>总条数。</summary>
    public int Total => _total;

    /// <summary>当前页码（从 1 开始）。</summary>
    public int Page => _page;

    /// <summary>总页数（至少 1）。</summary>
    public int PageCount => Math.Max(1, (_total + _pageSize - 1) / _pageSize);

    /// <summary>摘要文本（「共 N 条 · 第 x / y 页」）。</summary>
    public string Summary => $"共 {_total.ToString(CultureInfo.InvariantCulture)} 条 · 第 {_page.ToString(CultureInfo.InvariantCulture)} / {PageCount.ToString(CultureInfo.InvariantCulture)} 页";

    /// <summary>页码按钮（上一页 / 页码 / 省略号 / 下一页）。</summary>
    public IReadOnlyList<PageButtonItem> Buttons { get; private set; } = [];

    /// <summary>上一页命令。</summary>
    public RelayCommand PreviousCommand { get; }

    /// <summary>下一页命令。</summary>
    public RelayCommand NextCommand { get; }

    /// <summary>设置总条数并重建页码；当前页越界时回落到末页。</summary>
    /// <param name="total">总条数。</param>
    public void SetTotal(int total)
    {
        _total = Math.Max(0, total);
        if (_page > PageCount)
        {
            _page = PageCount;
        }

        if (_page < 1)
        {
            _page = 1;
        }

        Rebuild();
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Page));
        OnPropertyChanged(nameof(PageCount));
        PreviousCommand.RaiseCanExecuteChanged();
        NextCommand.RaiseCanExecuteChanged();
    }

    /// <summary>跳到指定页（越界忽略；与当前页相同不触发事件）。</summary>
    /// <param name="page">目标页码（从 1 开始）。</param>
    public void MoveTo(int page)
    {
        var target = Math.Clamp(page, 1, PageCount);
        if (target == _page)
        {
            return;
        }

        _page = target;
        Rebuild();
        OnPropertyChanged(nameof(Page));
        OnPropertyChanged(nameof(Summary));
        PreviousCommand.RaiseCanExecuteChanged();
        NextCommand.RaiseCanExecuteChanged();
        PageChanged?.Invoke(_page);
    }

    /// <summary>当前页的条目切片范围（起、止索引，止为开区间）。</summary>
    /// <param name="count">当前集合条数。</param>
    public (int Start, int End) Slice(int count)
    {
        if (count <= 0)
        {
            return (0, 0);
        }

        var start = Math.Min((_page - 1) * _pageSize, count);
        var end = Math.Min(start + _pageSize, count);
        return (start, end);
    }

    private void Rebuild()
    {
        var pages = PageCount;
        var items = new List<PageButtonItem>(10)
        {
            new("‹", Math.Max(1, _page - 1), false, _page > 1),
        };
        var numbers = new SortedSet<int> { 1, pages };
        for (var n = _page - 1; n <= _page + 1; n++)
        {
            if (n >= 1 && n <= pages)
            {
                numbers.Add(n);
            }
        }

        var previous = 0;
        foreach (var n in numbers)
        {
            if (previous != 0 && n - previous > 1)
            {
                items.Add(new PageButtonItem("…", 0, false, false, IsEllipsis: true));
            }

            items.Add(new PageButtonItem(n.ToString(CultureInfo.InvariantCulture), n, n == _page, true));
            previous = n;
        }

        items.Add(new PageButtonItem("›", Math.Min(pages, _page + 1), false, _page < pages));
        Buttons = items;
    }
}
