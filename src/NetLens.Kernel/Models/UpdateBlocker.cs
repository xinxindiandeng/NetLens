namespace NetLens.Kernel.Models;

/// <summary>计划阻塞/告警项（主文档 §3.8.1）。</summary>
/// <param name="Code">错误码/标识。</param>
/// <param name="Severity">级别。</param>
/// <param name="Message">说明。</param>
/// <param name="ComponentId">关联组件（可空）。</param>
/// <param name="Hint">处理建议（可空）。</param>
public sealed record UpdateBlocker(
    string Code,
    UpdateBlockerSeverity Severity,
    string Message,
    string? ComponentId = null,
    string? Hint = null);
