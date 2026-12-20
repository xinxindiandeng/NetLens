namespace NetLens.Kernel.Errors;

using NetLens.Kernel.Contracts;

/// <summary>空日志落点（测试与 AOT 最小包使用）。</summary>
public sealed class NullLogSink : ILogSink
{
    /// <summary>单例。</summary>
    public static NullLogSink Instance { get; } = new();

    private NullLogSink()
    {
    }

    /// <inheritdoc />
    public LogLevel MinLevel => LogLevel.Critical;

    /// <inheritdoc />
    public void Write(in LogEntry entry)
    {
    }

    /// <inheritdoc />
    public void Flush()
    {
    }
}
