namespace NetLens.Kernel.Primitives;

/// <summary>Unix 纳秒时间戳换算（抓包源与 pcapng 常用）。</summary>
public static class UnixNanosClock
{
    private const long NanosPerTick = 100;
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;

    /// <summary>纳秒时间戳 → <see cref="DateTimeOffset"/>（UTC）。</summary>
    public static DateTimeOffset ToDateTime(long nanoseconds)
    {
        var ticks = nanoseconds / NanosPerTick;
        return Epoch.AddTicks(ticks);
    }

    /// <summary><see cref="DateTimeOffset"/> → Unix 纳秒时间戳。</summary>
    public static long FromDateTime(DateTimeOffset time)
    {
        var ticks = (time.ToUniversalTime() - Epoch).Ticks;
        return ticks * NanosPerTick;
    }
}
