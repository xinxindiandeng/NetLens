namespace NetLens.Kernel.Models;

/// <summary>阻塞/告警级别（主文档 §3.8.1）。</summary>
public enum UpdateBlockerSeverity
{
    /// <summary>提示信息。</summary>
    Info,

    /// <summary>告警（不阻断）。</summary>
    Warning,

    /// <summary>阻塞（必须解除后才能执行）。</summary>
    Blocker,
}
