namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Errors;

/// <summary>轻量日志落点（内核零依赖；落地 sink 在宿主装配）。</summary>
public interface ILogSink
{
    /// <summary>最低记录级别。</summary>
    LogLevel MinLevel { get; }

    /// <summary>写入一条结构化日志。</summary>
    void Write(in LogEntry entry);

    /// <summary>刷新缓冲。</summary>
    void Flush();
}
