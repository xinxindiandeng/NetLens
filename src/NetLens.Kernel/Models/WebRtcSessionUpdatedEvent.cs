namespace NetLens.Kernel.Models;

/// <summary>WebRTC 会话更新领域事件（<c>IEventBus</c> 发布，<c>RealtimeService</c>/UI 订阅；主文档 §3.6.4）。</summary>
/// <param name="CaptureSessionId">所属抓包会话 ID。</param>
/// <param name="Session">更新后的 WebRTC 会话。</param>
/// <param name="At">事件时间。</param>
public sealed record WebRtcSessionUpdatedEvent(
    long CaptureSessionId,
    WebRtcSession Session,
    DateTimeOffset At);
