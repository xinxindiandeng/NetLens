namespace NetLens.Modules.Automation;

using NetLens.Kernel.Contracts;

/// <summary>每秒配额（M21）：WebHook 回调 / 转发器共享令牌桶的简单实现，超限丢弃并计数，不排队膨胀。</summary>
public sealed class AutomationBudget
{
    private readonly object _sync = new();
    private readonly IClock _clock;
    private long _windowSecond;
    private int _used;

    /// <summary>构造配额器。</summary>
    /// <param name="maxPerSecond">每秒上限（缺省 20，至少 1）。</param>
    /// <param name="clock">时钟（可空，用系统时钟）。</param>
    public AutomationBudget(int maxPerSecond = 20, IClock? clock = null)
    {
        MaxPerSecond = Math.Max(1, maxPerSecond);
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>每秒上限。</summary>
    public int MaxPerSecond { get; }

    /// <summary>累计丢弃数。</summary>
    public int Dropped { get; private set; }

    /// <summary>尝试消耗一次配额；当前秒已满返回 <c>false</c> 并累加丢弃数。</summary>
    public bool TryConsume()
    {
        var second = _clock.UtcNow.ToUnixTimeSeconds();
        lock (_sync)
        {
            if (second != _windowSecond)
            {
                _windowSecond = second;
                _used = 0;
            }

            if (_used >= MaxPerSecond)
            {
                Dropped++;
                return false;
            }

            _used++;
            return true;
        }
    }
}
