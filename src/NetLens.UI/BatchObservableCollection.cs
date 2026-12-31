namespace NetLens.UI;

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

/// <summary>
/// 批量通知集合（F299 / UI 规范 §30.2 / 主文档 §7.1）：
/// 沿用 <see cref="ObservableCollection{T}"/> 的列表语义（可直接绑定到 <c>Ui.TableList</c> 与 Avalonia <c>ListBox</c>），
/// 但**不逐条**抛出 <see cref="INotifyPropertyChanged.PropertyChanged"/> 与 <see cref="INotifyCollectionChanged.CollectionChanged"/>：
/// <list type="bullet">
/// <item>每次变更先立即落到内部列表（<c>Count</c> / 索引 / 枚举始终反映最新状态），通知则统一挂起。</item>
/// <item>同一刷新窗口（默认 33 ms，约 30 Hz）内的多次**尾部追加**合并为一条多元素 <c>Add</c> 通知；
/// 期间的插入 / 删除 / 覆盖 / 清空 / 整体替换合并为一条 <c>Reset</c> 通知（按最保守语义刷新视图）。</item>
/// <item>距上次刷新已超过窗口时，在下一次变更后自动刷新；写入静默后的尾批由调用方显式调用 <see cref="Flush"/> 冲刷
/// （例如界面轮询在每批写入结束后调用）。</item>
/// <item>构造时传 <see cref="TimeSpan.Zero"/> 表示不合并（每次变更立即通知，等价于普通 <see cref="ObservableCollection{T}"/>）。</item>
/// </list>
/// 时钟可注入（<c>clockMs</c>），所以时间窗行为完全确定、可 headless 单测。
/// 线程约定与 <see cref="ObservableCollection{T}"/> 相同：**必须在 UI 线程使用，非线程安全**。
/// </summary>
/// <typeparam name="T">行元素类型。</typeparam>
public sealed class BatchObservableCollection<T> : ObservableCollection<T>
{
    /// <summary>默认刷新窗口：33 ms（约 30 Hz，主文档 §7.1「列表 1 万条/秒下 30 Hz 批量刷新」）。</summary>
    public static readonly TimeSpan DefaultFlushInterval = TimeSpan.FromMilliseconds(33);

    private readonly TimeSpan _interval;
    private readonly long _intervalMs;
    private readonly Func<long> _clockMs;

    // 挂起的通知状态（仅 UI 线程写入/消费，无需加锁）：
    private bool _suppress;         // base 集合方法执行期间压制基类逐条通知
    private bool _dirty;            // 自上次刷新以来有尚未通知的变更
    private bool _resetPending;     // 需要发 Reset（插入/删除/覆盖/清空/整体替换）
    private bool _appendPending;    // 仅尾部追加，可合并为一条多元素 Add
    private int _appendStart;       // 合并追加的起始索引
    private int _appendCount;       // 合并追加的条数
    private bool _countChanged;     // 需要通知 Count
    private bool _indexerPending;   // 需要通知 Item[]

    private long _lastFlushMs;      // 上次刷新时刻（注入时钟毫秒；null 表示尚未刷新过）
    private bool _hasFlushed;       // 是否已刷新过（区分「从未刷新」与「首次刷新发生在时钟 0」）
    private long _mutations;        // 变更调用次数（方法级：AddRange/ReplaceAll 各计 1 次）
    private long _flushes;          // 实际发出通知的刷新次数

    /// <summary>构造批量集合（默认 33 ms 合并窗口、系统单调时钟）。</summary>
    public BatchObservableCollection()
        : this(null, null)
    {
    }

    /// <summary>构造批量集合。</summary>
    /// <param name="flushInterval">刷新窗口（缺省 <see cref="DefaultFlushInterval"/>；<see cref="TimeSpan.Zero"/> 表示每次变更立即通知）。</param>
    /// <param name="clockMs">毫秒时钟（缺省 <see cref="Environment.TickCount64"/>，测试可注入）。</param>
    /// <exception cref="ArgumentOutOfRangeException">刷新窗口为负。</exception>
    public BatchObservableCollection(TimeSpan? flushInterval = null, Func<long>? clockMs = null)
    {
        var interval = flushInterval ?? DefaultFlushInterval;
        if (interval < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(flushInterval),
                interval,
                "刷新窗口不能为负（TimeSpan.Zero 表示每次变更立即通知）。");
        }

        _interval = interval;
        // 向上取整到整数毫秒：保证两次刷新至少间隔一个完整窗口；TimeSpan.Zero 表示立即模式（不合并）。
        _intervalMs = interval == TimeSpan.Zero ? 0 : Math.Max(1, (long)Math.Ceiling(interval.TotalMilliseconds));
        _clockMs = clockMs ?? (static () => Environment.TickCount64);
    }

    /// <summary>当前刷新窗口。</summary>
    public TimeSpan FlushInterval => _interval;

    /// <summary>是否有挂起未通知的变更。</summary>
    public bool HasPendingNotifications => _dirty;

    /// <summary>累计变更调用次数（写入次数，不代表通知次数）。</summary>
    public long MutationCount => _mutations;

    /// <summary>累计实际发出通知的刷新次数（合并效果 = <see cref="MutationCount"/> 对 <see cref="FlushCount"/> 的压缩）。</summary>
    public long FlushCount => _flushes;

    /// <summary>
    /// 立即冲刷挂起的通知：追加类变更合并为一条多元素 <c>Add</c>，其余合并为一条 <c>Reset</c>；
    /// 并补发 <c>Count</c> / <c>Item[]</c> 属性通知（顺序与 <see cref="ObservableCollection{T}"/> 一致：先属性后集合）。
    /// </summary>
    /// <returns>本次是否有通知被发出。</returns>
    public bool Flush()
    {
        if (!_dirty)
        {
            return false;
        }

        FlushCore(_clockMs());
        return true;
    }

    /// <summary>批量追加（等价于连续调用 <c>Add</c>，但只计 1 次变更并合并通知）。</summary>
    /// <param name="items">待追加的元素；空序列为空操作。</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> 为 <c>null</c>。</exception>
    public void AddRange(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var list = items.ToList();
        if (list.Count == 0)
        {
            return;
        }

        var start = Items.Count;
        foreach (var item in list)
        {
            Items.Add(item);
        }

        _mutations++;
        // 直接写 Items 不触发基类通知，这里统一登记为「尾部追加」。
        NoteChange(append: true, start, list.Count, countChanged: true);
        MaybeFlush();
    }

    /// <summary>整体替换内容（刷新列表用）：等价于清空后重填，合并为一条 <c>Reset</c> 通知。</summary>
    /// <param name="items">新的全部内容。</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> 为 <c>null</c>。</exception>
    public void ReplaceAll(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var list = items.ToList();
        var oldCount = Items.Count;

        Items.Clear();
        foreach (var item in list)
        {
            Items.Add(item);
        }

        _mutations++;
        NoteReset(countChanged: oldCount != list.Count);
        MaybeFlush();
    }

    /// <inheritdoc />
    protected override void InsertItem(int index, T item)
    {
        // 尾部追加（Add / Insert(Count, x)）可合并；中间插入只能 Reset。
        var append = index == Items.Count;
        _suppress = true;
        try
        {
            base.InsertItem(index, item);
        }
        finally
        {
            _suppress = false;
        }

        _mutations++;
        NoteChange(append, index, 1, countChanged: true);
        MaybeFlush();
    }

    /// <inheritdoc />
    protected override void RemoveItem(int index)
    {
        _suppress = true;
        try
        {
            base.RemoveItem(index);
        }
        finally
        {
            _suppress = false;
        }

        _mutations++;
        NoteReset(countChanged: true);
        MaybeFlush();
    }

    /// <inheritdoc />
    protected override void SetItem(int index, T item)
    {
        // 值未变时不算变更（避免无意义的视图刷新）。
        if (EqualityComparer<T>.Default.Equals(Items[index], item))
        {
            return;
        }

        _suppress = true;
        try
        {
            base.SetItem(index, item);
        }
        finally
        {
            _suppress = false;
        }

        _mutations++;
        NoteReset(countChanged: false);
        MaybeFlush();
    }

    /// <inheritdoc />
    protected override void ClearItems()
    {
        // 空集合清空视为无操作（不产生空 Reset 通知）。
        if (Items.Count == 0)
        {
            return;
        }

        _suppress = true;
        try
        {
            base.ClearItems();
        }
        finally
        {
            _suppress = false;
        }

        _mutations++;
        NoteReset(countChanged: true);
        MaybeFlush();
    }

    /// <inheritdoc />
    protected override void MoveItem(int oldIndex, int newIndex)
    {
        if (oldIndex == newIndex)
        {
            return;
        }

        _suppress = true;
        try
        {
            base.MoveItem(oldIndex, newIndex);
        }
        finally
        {
            _suppress = false;
        }

        _mutations++;
        NoteReset(countChanged: false);
        MaybeFlush();
    }

    /// <summary>基类在集合方法内部抛通知时，压制成「先记录、后合并」。</summary>
    /// <inheritdoc />
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        base.OnPropertyChanged(e);
    }

    /// <summary>基类在集合方法内部抛集合通知时，压制成「先记录、后合并」。</summary>
    /// <inheritdoc />
    protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        base.OnCollectionChanged(e);
    }

    // 登记一次变更：尾部追加且与前一批次连续 → 扩展 Add 区间；否则（或已有 Reset）→ 记为需要 Reset。
    private void NoteChange(bool append, int index, int count, bool countChanged)
    {
        _dirty = true;
        _indexerPending = true;
        _countChanged |= countChanged;

        if (!append || _resetPending)
        {
            _resetPending = true;
            _appendPending = false;
            _appendCount = 0;
            return;
        }

        if (_appendPending)
        {
            if (index == _appendStart + _appendCount)
            {
                _appendCount += count;
            }
            else
            {
                // 非连续追加（正常尾部 Add 不会发生，防御性退回 Reset）。
                _resetPending = true;
                _appendPending = false;
                _appendCount = 0;
            }

            return;
        }

        _appendPending = true;
        _appendStart = index;
        _appendCount = count;
    }

    // 登记一次不可合并为追加的变更（重置为 Reset 语义）。
    private void NoteReset(bool countChanged)
    {
        _dirty = true;
        _indexerPending = true;
        _countChanged |= countChanged;
        _resetPending = true;
        _appendPending = false;
        _appendCount = 0;
    }

    // 到达刷新窗口（或从未刷新过 / 立即模式）时自动冲刷。
    private void MaybeFlush()
    {
        if (!_dirty)
        {
            return;
        }

        var now = _clockMs();
        if (_intervalMs == 0 || !_hasFlushed || now - _lastFlushMs >= _intervalMs)
        {
            FlushCore(now);
        }
    }

    // 唯一发通知出口：先快照挂起状态并清空，再按「Count → Item[] → CollectionChanged」顺序抛出。
    private void FlushCore(long now)
    {
        var reset = _resetPending;
        var countChanged = _countChanged;
        var indexer = _indexerPending || countChanged || reset;
        var start = _appendStart;
        List<T>? added = null;

        if (!reset && _appendPending && _appendCount > 0 && start >= 0 && start + _appendCount <= Items.Count)
        {
            added = new List<T>(_appendCount);
            for (var i = 0; i < _appendCount; i++)
            {
                added.Add(Items[start + i]);
            }
        }
        else if (!reset && _appendPending)
        {
            // 区间与实际内容不一致（防御）：退回最保守的 Reset。
            reset = true;
        }

        _dirty = false;
        _resetPending = false;
        _appendPending = false;
        _appendStart = 0;
        _appendCount = 0;
        _countChanged = false;
        _indexerPending = false;
        _lastFlushMs = now;
        _hasFlushed = true;
        _flushes++;

        if (countChanged)
        {
            base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        }

        if (indexer)
        {
            base.OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        }

        if (reset)
        {
            base.OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
        else if (added is not null)
        {
            base.OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, added, start));
        }
    }
}
