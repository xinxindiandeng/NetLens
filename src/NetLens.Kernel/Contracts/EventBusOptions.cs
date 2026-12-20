namespace NetLens.Kernel.Contracts;

/// <summary>事件总线选项。</summary>
public sealed record EventBusOptions(
    int ChannelCapacity = 4096,
    bool IsolateHandlers = true,
    int MaxConsecutiveHandlerFailures = 5);
