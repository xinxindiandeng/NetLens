namespace NetLens.UI.Tests;

using System.Collections.Specialized;
using System.ComponentModel;
using Xunit;

/// <summary>
/// 批量通知集合测试（F299）：覆盖默认 30 Hz 窗口与参数校验、窗口内尾部追加合并为一条多元素 Add、
/// 窗口到期后的自动刷新、显式 Flush 冲刷尾批、非追加变更合并为 Reset、立即模式（窗口为 0）、
/// ReplaceAll 整体替换、空操作不产生通知，以及属性通知顺序（Count → Item[] → CollectionChanged）。
/// 全部用注入的假时钟驱动，不依赖真实时间。
/// </summary>
public sealed class BatchObservableCollectionTests
{
    private static readonly int[] FirstThree = [1, 2, 3];
    private static readonly int[] OneTwoThreeFourFive = [1, 2, 3, 4, 5];

    [Fact]
    public void Defaults_AreApproximately30Hz_AndNegativeIntervalThrows()
    {
        var collection = new BatchObservableCollection<int>();

        // 默认窗口 33 ms（约 30 Hz，F299 / 主文档 §7.1）。
        Assert.Equal(TimeSpan.FromMilliseconds(33), collection.FlushInterval);
        Assert.Equal(TimeSpan.FromMilliseconds(33), BatchObservableCollection<int>.DefaultFlushInterval);
        Assert.False(collection.HasPendingNotifications);
        Assert.Equal(0, collection.MutationCount);
        Assert.Equal(0, collection.FlushCount);

        // 负窗口直接拒绝；0 窗口合法（立即模式）。
        Assert.Throws<ArgumentOutOfRangeException>(() => new BatchObservableCollection<int>(TimeSpan.FromMilliseconds(-1)));
        Assert.Equal(TimeSpan.Zero, new BatchObservableCollection<int>(TimeSpan.Zero).FlushInterval);
    }

    [Fact]
    public void Appends_WithinWindow_CoalesceIntoOneAdd_AndFlushEmitsTrailingBatch()
    {
        long now = 0;
        var collection = new BatchObservableCollection<int>(TimeSpan.FromMilliseconds(33), () => now);
        var collectionEvents = new List<NotifyCollectionChangedEventArgs>();
        var propertyNames = new List<string?>();
        collection.CollectionChanged += (_, e) => collectionEvents.Add(e);
        ((INotifyPropertyChanged)collection).PropertyChanged += (_, e) => propertyNames.Add(e.PropertyName);

        // 首次写入：立即刷新（1 个元素）。
        collection.Add(1);
        var first = Assert.Single(collectionEvents);
        Assert.Equal(NotifyCollectionChangedAction.Add, first.Action);
        Assert.Equal(0, first.NewStartingIndex);
        Assert.Equal([1], first.NewItems!.Cast<int>().ToArray());
        Assert.Equal(["Count", "Item[]"], propertyNames);

        // 同一 33 ms 窗口内继续追加：内容立即生效，但不新增通知。
        now = 10;
        collection.Add(2);
        collection.Add(3);
        now = 32;
        collection.Add(4);
        Assert.Single(collectionEvents);
        Assert.Equal(OneTwoThreeFourFive[..4], collection.ToArray()); // [1,2,3,4]
        Assert.True(collection.HasPendingNotifications);
        Assert.Equal(4, collection.MutationCount);
        Assert.Equal(1, collection.FlushCount);

        // 窗口到期后的下一次追加：把挂起的 2,3,4 与本次 5 合并为一条多元素 Add。
        now = 33;
        collection.Add(5);
        Assert.Equal(2, collectionEvents.Count);
        var second = collectionEvents[1];
        Assert.Equal(NotifyCollectionChangedAction.Add, second.Action);
        Assert.Equal(1, second.NewStartingIndex);
        Assert.Equal([2, 3, 4, 5], second.NewItems!.Cast<int>().ToArray());
        Assert.Equal(["Count", "Item[]", "Count", "Item[]"], propertyNames);
        Assert.Equal(2, collection.FlushCount);
        Assert.False(collection.HasPendingNotifications);
        Assert.Equal(OneTwoThreeFourFive, collection.ToArray());

        // 再次进入窗口内：写入挂起，由调用方显式 Flush 冲刷尾批。
        now = 40;
        collection.Add(6);
        Assert.Equal(2, collectionEvents.Count);
        Assert.True(collection.Flush());
        Assert.Equal(3, collectionEvents.Count);
        var trailing = collectionEvents[2];
        Assert.Equal(NotifyCollectionChangedAction.Add, trailing.Action);
        Assert.Equal(5, trailing.NewStartingIndex);
        Assert.Equal([6], trailing.NewItems!.Cast<int>().ToArray());
        Assert.Equal(3, collection.FlushCount);

        // 没有挂起变更时 Flush 不发通知。
        Assert.False(collection.Flush());
        Assert.Equal(3, collectionEvents.Count);
    }

    [Fact]
    public void NonAppendMutations_CoalesceIntoReset()
    {
        long now = 0;
        var collection = new BatchObservableCollection<int>(TimeSpan.FromMilliseconds(33), () => now);
        var collectionEvents = new List<NotifyCollectionChangedEventArgs>();
        var propertyNames = new List<string?>();
        collection.CollectionChanged += (_, e) => collectionEvents.Add(e);
        ((INotifyPropertyChanged)collection).PropertyChanged += (_, e) => propertyNames.Add(e.PropertyName);

        // AddRange 首次写入：3 条合并为一条多元素 Add（仅 1 次变更、1 次通知）。
        collection.AddRange(FirstThree);
        var added = Assert.Single(collectionEvents);
        Assert.Equal(NotifyCollectionChangedAction.Add, added.Action);
        Assert.Equal(0, added.NewStartingIndex);
        Assert.Equal(FirstThree, added.NewItems!.Cast<int>().ToArray());
        Assert.Equal(1, collection.MutationCount);

        // 窗口内混合：删除 + 追加 + 覆盖 → 全部归入一条 Reset。
        now = 5;
        collection.RemoveAt(0); // [2,3]
        collection.Add(4);      // [2,3,4]
        now = 6;
        collection[0] = 20;     // [20,3,4]，覆盖不改变 Count
        Assert.Single(collectionEvents);
        Assert.Equal([20, 3, 4], collection.ToArray());

        now = 40;
        Assert.True(collection.Flush());
        Assert.Equal(2, collectionEvents.Count);
        Assert.Equal(NotifyCollectionChangedAction.Reset, collectionEvents[1].Action);

        // 二次刷新只补 Count + Item[]（变化期间净条数 3→3 但发生过增删，仍按 Count 通知）。
        Assert.Equal(["Count", "Item[]", "Count", "Item[]"], propertyNames);
        Assert.Equal(2, collection.FlushCount);
        Assert.False(collection.HasPendingNotifications);
    }

    [Fact]
    public void InsertMoveClear_ProduceReset_AndClearingEmptyIsNoOp()
    {
        long now = 0;
        var collection = new BatchObservableCollection<int>(TimeSpan.FromMilliseconds(33), () => now);
        var collectionEvents = new List<NotifyCollectionChangedEventArgs>();
        collection.CollectionChanged += (_, e) => collectionEvents.Add(e);

        collection.AddRange([3, 1, 2]); // 立即 Add
        Assert.Single(collectionEvents);

        // 中间插入与移动都不可合并为追加 → Reset。
        now = 1;
        collection.Insert(0, 9); // [9,3,1,2]
        collection.Move(0, 2);   // [3,1,9,2]
        now = 40;
        Assert.True(collection.Flush());
        Assert.Equal(2, collectionEvents.Count);
        Assert.Equal(NotifyCollectionChangedAction.Reset, collectionEvents[1].Action);
        Assert.Equal([3, 1, 9, 2], collection.ToArray());

        // 清空同样走 Reset；空集合再清空不产生变更与通知。
        now = 45;
        collection.Clear();
        Assert.Equal(2, collectionEvents.Count);
        now = 80;
        Assert.True(collection.Flush());
        Assert.Equal(3, collectionEvents.Count);
        Assert.Equal(NotifyCollectionChangedAction.Reset, collectionEvents[2].Action);
        Assert.Empty(collection);

        var mutations = collection.MutationCount;
        collection.Clear();
        Assert.Equal(mutations, collection.MutationCount);
        Assert.False(collection.HasPendingNotifications);
        Assert.False(collection.Flush());
        Assert.Equal(3, collectionEvents.Count);
    }

    [Fact]
    public void ZeroInterval_NotifiesEveryMutationImmediately()
    {
        var collection = new BatchObservableCollection<int>(TimeSpan.Zero, () => 0);
        var actions = new List<NotifyCollectionChangedAction>();
        collection.CollectionChanged += (_, e) => actions.Add(e.Action);

        collection.Add(1);
        collection.Add(2);
        collection.Add(3);
        collection.RemoveAt(0);
        collection.AddRange([7, 8]);

        // 立即模式：4 次单条变更各 1 条通知，AddRange 合并为 1 条多元素 Add。
        Assert.Equal(
            [
                NotifyCollectionChangedAction.Add,
                NotifyCollectionChangedAction.Add,
                NotifyCollectionChangedAction.Add,
                NotifyCollectionChangedAction.Reset,
                NotifyCollectionChangedAction.Add,
            ],
            actions);
        Assert.Equal([2, 3, 7, 8], collection.ToArray());
        Assert.Equal(5, collection.FlushCount);
        Assert.Equal(5, collection.MutationCount);
        Assert.False(collection.HasPendingNotifications);
    }

    [Fact]
    public void ReplaceAll_ReplacesContent_AndEmitsSingleReset_WithCountOnlyWhenCountChanged()
    {
        long now = 0;
        var collection = new BatchObservableCollection<int>(TimeSpan.FromMilliseconds(33), () => now);
        var collectionEvents = new List<NotifyCollectionChangedEventArgs>();
        var propertyNames = new List<string?>();
        collection.CollectionChanged += (_, e) => collectionEvents.Add(e);
        ((INotifyPropertyChanged)collection).PropertyChanged += (_, e) => propertyNames.Add(e.PropertyName);

        collection.Add(1); // 首次立即刷新
        Assert.Single(collectionEvents);

        // 整体替换：窗口内挂起，显式冲刷为一条 Reset；条数 1→2 需通知 Count。
        now = 5;
        collection.ReplaceAll([7, 8]);
        Assert.Equal([7, 8], collection.ToArray());
        Assert.Single(collectionEvents);
        now = 40;
        Assert.True(collection.Flush());
        Assert.Equal(NotifyCollectionChangedAction.Reset, collectionEvents[^1].Action);
        Assert.Equal(["Count", "Item[]", "Count", "Item[]"], propertyNames);
        Assert.Equal(2, collection.FlushCount);

        // 条数不变的整体替换：只通知 Item[]（不通知 Count）。
        var before = propertyNames.Count;
        now = 41;
        collection.ReplaceAll([9, 10]);
        now = 80;
        Assert.True(collection.Flush());
        Assert.Equal(NotifyCollectionChangedAction.Reset, collectionEvents[^1].Action);
        Assert.Equal(["Item[]"], propertyNames.Skip(before).ToArray());
        Assert.Equal([9, 10], collection.ToArray());
    }

    [Fact]
    public void NoOpMutations_RaiseNothing_AndAreNotCounted()
    {
        var collection = new BatchObservableCollection<int>(TimeSpan.Zero, () => 0);
        collection.AddRange([5]);
        var events = 0;
        var properties = 0;
        collection.CollectionChanged += (_, _) => events++;
        ((INotifyPropertyChanged)collection).PropertyChanged += (_, _) => properties++;

        collection.AddRange([]);          // 空序列：空操作
        collection[0] = 5;                // 值相同：空操作
        Assert.False(collection.Remove(42)); // 不存在：空操作

        // 三个空操作都不产生通知，也不计入变更次数（此前仅 AddRange 计 1 次）。
        Assert.Equal(0, events);
        Assert.Equal(0, properties);
        Assert.Equal([5], collection.ToArray());
        Assert.Equal(1, collection.MutationCount);

        // 抓到一个非空集合：立即可见模式下清除发一条 Reset；空集合再清空为无操作。
        collection.Clear();
        Assert.Equal(1, events);
        collection.Clear();
        Assert.Equal(1, events);
        Assert.Equal(2, collection.MutationCount);
        Assert.Equal([], collection.ToArray());
        Assert.False(collection.Flush());
    }
}
