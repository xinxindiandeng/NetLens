namespace NetLens.Cli.Logging;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;

/// <summary>控制台日志落点：写 stderr，保持 stdout 只输出命令结果。</summary>
public sealed class ConsoleLogSink : ILogSink
{
    /// <summary>构造控制台落点。</summary>
    public ConsoleLogSink(LogLevel minLevel = LogLevel.Warn)
    {
        MinLevel = minLevel;
    }

    /// <inheritdoc />
    public LogLevel MinLevel { get; }

    /// <inheritdoc />
    public void Write(in LogEntry entry)
    {
        if (entry.Level < MinLevel)
        {
            return;
        }

        Console.Error.WriteLine($"[{entry.At:HH:mm:ss}][{entry.Level}][{entry.EventId}] {entry.Message}");
    }

    /// <inheritdoc />
    public void Flush() => Console.Error.Flush();
}
