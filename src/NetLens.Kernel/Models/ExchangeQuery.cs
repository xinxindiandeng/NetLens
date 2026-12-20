namespace NetLens.Kernel.Models;

/// <summary>应用层会话查询条件（会话内按确定性顺序返回）。</summary>
public sealed record ExchangeQuery(
    long SessionId,
    long? FlowId = null,
    string? Method = null,
    int? StatusCode = null,
    string? HostContains = null,
    string? PathContains = null,
    int MaxLimit = 2000);
