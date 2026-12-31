namespace NetLens.Kernel.Errors;

using NetLens.Kernel.Contracts;

/// <summary>
/// 扇出多个日志落点：单个 sink 异常不影响其他 sink。
/// <para>实现 <see cref="IDisposable"/> 是必需的：<see cref="LogPipeline.Dispose"/> 只释放「本身是 IDisposable」的落点，
/// 若这里不透传，包裹在内的文件落点（<see cref="FileLogSink"/>）不会被关闭，进程内日志文件句柄会一直占用到 GC。</para>
/// </summary>
public sealed class CompositeLogSink : ILogSink, IDisposable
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

    /// <summary>释放可释放的落点（单个落点异常被隔离，不影响其他落点释放）。</summary>
    public void Dispose()
    {
        foreach (var sink in _sinks)
        {
            if (sink is not IDisposable disposable)
            {
                continue;
            }

            try
            {
                disposable.Dispose();
            }
            catch (Exception)
            {
                FaultedSinkCount++;
            }
        }
    }
}
