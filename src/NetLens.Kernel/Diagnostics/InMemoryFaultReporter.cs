namespace NetLens.Kernel.Diagnostics;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>内存故障上报最小实现：保留最近 N 条故障（仅元数据，不落盘）。</summary>
public sealed class InMemoryFaultReporter : IFaultReporter
{
    private readonly object _sync = new();
    private readonly Queue<FaultEvent> _faults = new();
    private readonly int _capacity;

    /// <summary>创建故障记录器。</summary>
    /// <param name="capacity">最多保留条数（默认 200，必须大于 0）。</param>
    public InMemoryFaultReporter(int capacity = 200)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "故障保留条数必须大于 0。");
        }

        _capacity = capacity;
    }

    /// <inheritdoc />
    public void Report(FaultEvent fault)
    {
        ArgumentNullException.ThrowIfNull(fault);
        lock (_sync)
        {
            while (_faults.Count >= _capacity)
            {
                _faults.Dequeue();
            }

            _faults.Enqueue(fault);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<FaultEvent> Recent(int max = 50)
    {
        if (max <= 0)
        {
            return [];
        }

        lock (_sync)
        {
            var items = _faults.ToArray();
            var skip = Math.Max(0, items.Length - max);
            return items[skip..];
        }
    }
}
