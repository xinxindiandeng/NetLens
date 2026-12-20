namespace NetLens.Kernel.Errors;

/// <summary>结构化日志条目（字段对齐主文档 §11.2）。</summary>
public sealed record LogEntry(
    DateTimeOffset At,
    LogLevel Level,
    string Category,
    string EventId,
    string Message,
    Exception? Exception = null,
    Guid TraceId = default,
    long? SessionId = null,
    long? FlowId = null,
    long? PacketId = null,
    long? ExchangeId = null,
    string? ModuleId = null,
    string? DeviceId = null,
    string? UserAction = null,
    IReadOnlyDictionary<string, object?>? Props = null);
