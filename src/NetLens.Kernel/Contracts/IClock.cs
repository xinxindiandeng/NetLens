namespace NetLens.Kernel.Contracts;

/// <summary>时间抽象（可注入，测试不依赖系统时钟）。</summary>
public interface IClock
{
    /// <summary>当前 UTC 时间。</summary>
    DateTimeOffset UtcNow { get; }

    /// <summary>当前 Unix 纳秒时间戳。</summary>
    long TimestampNanos { get; }
}
