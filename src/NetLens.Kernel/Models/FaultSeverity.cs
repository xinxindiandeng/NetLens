namespace NetLens.Kernel.Models;

/// <summary>故障严重度（主文档 §11.4 错误报告契约）。</summary>
public enum FaultSeverity
{
    /// <summary>可恢复（已降级/重试）。</summary>
    Recoverable,

    /// <summary>功能降级。</summary>
    Degraded,

    /// <summary>致命。</summary>
    Fatal,
}
