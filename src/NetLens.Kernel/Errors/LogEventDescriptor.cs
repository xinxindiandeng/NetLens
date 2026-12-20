namespace NetLens.Kernel.Errors;

/// <summary>事件码描述（诊断/文档/测试共用）。</summary>
public sealed record LogEventDescriptor(
    string Id,
    string Prefix,
    LogLevel Level,
    string MessageTemplate,
    bool Aggregated,
    string Owner);
