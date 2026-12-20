namespace NetLens.Kernel.Models;

/// <summary>一次应用层会话的时序（未观测到的阶段为 <c>null</c>）。</summary>
public sealed record ExchangeTiming(
    DateTimeOffset StartedAt,
    TimeSpan? Dns = null,
    TimeSpan? Connect = null,
    TimeSpan? Tls = null,
    TimeSpan? RequestSent = null,
    TimeSpan? TimeToFirstByte = null,
    TimeSpan? ContentDownload = null,
    TimeSpan? Total = null);
