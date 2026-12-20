namespace NetLens.Services.Capture;

using NetLens.Kernel.Models;

/// <summary>已启动（MVP 为已执行完成）的捕获会话句柄。</summary>
public sealed record CaptureSessionHandle(
    long SessionId,
    string Name,
    CaptureMode Mode,
    CaptureSourceKind SourceKind);
