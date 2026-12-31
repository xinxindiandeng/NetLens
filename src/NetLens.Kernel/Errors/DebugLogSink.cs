namespace NetLens.Kernel.Errors;

using System.Diagnostics;
using NetLens.Kernel.Contracts;

/// <summary>调试输出落点：写 <see cref="Debug"/>（DebugView/IDE 输出窗口），无文件 IO、可在 Release 下安全使用。</summary>
public sealed class DebugLogSink : ILogSink
{
    /// <summary>构造调试落点。</summary>
    /// <param name="minLevel">最低记录级别（缺省 <see cref="LogLevel.Debug"/>）。</param>
    /// <param name="includeException">是否附带异常堆栈（缺省 true）。</param>
    public DebugLogSink(LogLevel minLevel = LogLevel.Debug, bool includeException = true)
    {
        MinLevel = minLevel;
        IncludeException = includeException;
    }

    /// <inheritdoc />
    public LogLevel MinLevel { get; }

    /// <summary>是否附带异常堆栈。</summary>
    public bool IncludeException { get; }

    /// <inheritdoc />
    public void Write(in LogEntry entry)
    {
        if (entry.Level < MinLevel)
        {
            return;
        }

        var text = $"[{entry.Level}] {entry.EventId} {entry.Category}: {entry.Message}";
        Debug.WriteLine(IncludeException && entry.Exception is { } ex ? $"{text}{Environment.NewLine}{ex}" : text);
    }

    /// <inheritdoc />
    public void Flush() => Debug.Flush();
}
