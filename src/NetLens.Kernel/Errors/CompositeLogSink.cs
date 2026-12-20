namespace NetLens.Kernel.Errors;

using NetLens.Kernel.Contracts;

/// <summary>扇出多个日志落点：单个 sink 异常不影响其他 sink。</summary>
public sealed class CompositeLogSink : ILogSink
{
    private readonly IReadOnlyList<ILogSink> _sinks;

    /// <summary>构造组合落点。</summary>
    public CompositeLogSink(IReadOnlyList<ILogSink> sinks)
    {
        ArgumentNullException.ThrowIfNull(sinks);
        _sinks = sinks;
    }

    /// <inheritdoc />
    public LogLevel MinLevel
    {
        get
        {
            var min = LogLevel.Critical;
            foreach (var sink in _sinks)
            {
                if (sink.MinLevel < min)
                {
                    min = sink.MinLevel;
                }
            }

            return min;
        }
    }

    /// <summary>被隔离的 sink 异常计数。</summary>
    public long FaultedSinkCount { get; private set; }

    /// <inheritdoc />
    public void Write(in LogEntry entry)
    {
        foreach (var sink in _sinks)
        {
            if (entry.Level < sink.MinLevel)
            {
                continue;
            }

            try
            {
                sink.Write(in entry);
            }
            catch (Exception)
            {
                // 日志落点失败不得影响业务与其他落点；仅计数，避免递归写日志。
                FaultedSinkCount++;
            }
        }
    }

    /// <inheritdoc />
    public void Flush()
    {
        foreach (var sink in _sinks)
        {
            try
            {
                sink.Flush();
            }
            catch (Exception)
            {
                FaultedSinkCount++;
            }
        }
    }
}
