namespace NetLens.Kernel.Errors;

/// <summary>日志级别（语义稳定：Trace 逐步、Debug 诊断、Info 里程碑、Warn 可恢复、Error 失败）。</summary>
public enum LogLevel
{
    Trace,
    Debug,
    Info,
    Warn,
    Error,
    Critical,
}
