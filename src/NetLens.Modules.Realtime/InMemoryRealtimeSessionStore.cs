namespace NetLens.Modules.Realtime;

using System.Collections.Concurrent;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>WebRTC 会话/流统计内存存储（最小实现：仅进程内，持久化到 SQLite 待模块扩展）。</summary>
public sealed class InMemoryRealtimeSessionStore : IRealtimeSessionStore
{
    private readonly ConcurrentDictionary<long, WebRtcSession> _sessions = new();
    private readonly IClock _clock;

    /// <summary>创建内存会话存储。</summary>
    /// <param name="clock">时钟（可选）。</param>
    public InMemoryRealtimeSessionStore(IClock? clock = null) => _clock = clock ?? SystemClock.Instance;

    /// <inheritdoc />
    public ValueTask UpsertAsync(WebRtcSession session, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ct.ThrowIfCancellationRequested();
        _sessions[session.Id] = session;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<WebRtcSession?> GetAsync(long id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _sessions.TryGetValue(id, out var session);
        return ValueTask.FromResult(session);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<WebRtcSession>> QueryAsync(long captureSessionId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        IReadOnlyList<WebRtcSession> result = [.. _sessions.Values
            .Where(session => session.CaptureSessionId == captureSessionId)
            .OrderBy(static session => session.Id)];
        return ValueTask.FromResult(result);
    }

    /// <inheritdoc />
    public ValueTask SaveStreamStatsAsync(long sessionId, IReadOnlyList<RtpStreamStats> stats, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stats);
        ct.ThrowIfCancellationRequested();
        if (_sessions.TryGetValue(sessionId, out var existing))
        {
            _sessions[sessionId] = existing with { Streams = [.. stats], UpdatedAt = _clock.UtcNow };
        }

        return ValueTask.CompletedTask;
    }
}
