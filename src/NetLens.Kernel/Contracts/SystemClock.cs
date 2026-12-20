namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Primitives;

/// <summary>系统时钟实现（进程入口与默认组合根使用）。</summary>
public sealed class SystemClock : IClock
{
    /// <summary>单例。</summary>
    public static SystemClock Instance { get; } = new();

    private SystemClock()
    {
    }

    /// <inheritdoc />
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

    /// <inheritdoc />
    public long TimestampNanos => UnixNanosClock.FromDateTime(DateTimeOffset.UtcNow);
}
