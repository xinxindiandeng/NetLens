namespace NetLens.Services.Realtime;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 实时媒体编排服务（主文档 §5 <c>RealtimeService</c>）：组合 <see cref="ISrtpKeyProvider"/>、
/// <see cref="IRealtimeSessionStore"/> 与 <see cref="IEventBus"/>，提供 WebRTC 会话/流统计查询、
/// NSS Key Log 文件加载、手工密钥材料导入与清空；不做解密/解析，密钥只传引用且绝不写入日志。
/// </summary>
public sealed class RealtimeService : IDisposable
{
    private const string Category = "NetLens.Services.Realtime.RealtimeService";

    private readonly ISrtpKeyProvider _keys;
    private readonly IRealtimeSessionStore _sessions;
    private readonly IEventBus _events;
    private readonly IClock _clock;
    private readonly ILogSink _log;
    private readonly IFaultReporter? _faults;
    private readonly IDisposable _subscription;

    /// <summary>构造实时服务并订阅 WebRTC 会话更新事件。</summary>
    /// <param name="keys">SRTP 密钥来源契约。</param>
    /// <param name="sessions">WebRTC 会话存储契约。</param>
    /// <param name="events">领域事件总线。</param>
    /// <param name="clock">时钟（可选）。</param>
    /// <param name="log">日志落点（可选）。</param>
    /// <param name="faults">故障上报（可选）。</param>
    public RealtimeService(
        ISrtpKeyProvider keys,
        IRealtimeSessionStore sessions,
        IEventBus events,
        IClock? clock = null,
        ILogSink? log = null,
        IFaultReporter? faults = null)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(events);
        _keys = keys;
        _sessions = sessions;
        _events = events;
        _clock = clock ?? SystemClock.Instance;
        _log = log ?? NullLogSink.Instance;
        _faults = faults;
        _subscription = _events.Subscribe<WebRtcSessionUpdatedEvent>(OnSessionUpdatedAsync);
    }

    /// <summary>WebRTC 会话更新事件（由领域事件转发给 UI/调用方）。</summary>
    public event Action<WebRtcSessionUpdatedEvent>? SessionUpdated;

    /// <summary>当前生效的密钥来源。</summary>
    public WebRtcKeySource KeySource => _keys.ActiveSource;

    /// <summary>按抓包会话列出 WebRTC 会话。</summary>
    /// <param name="captureSessionId">抓包会话 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<IReadOnlyList<WebRtcSession>> ListSessionsAsync(long captureSessionId, CancellationToken ct)
    {
        if (captureSessionId <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "rtc.invalid_session", $"抓包会话 ID 非法：{captureSessionId}。"));
        }

        return await _sessions.QueryAsync(captureSessionId, ct).ConfigureAwait(false);
    }

    /// <summary>按 WebRTC 会话 ID 获取会话（不存在返回 <c>null</c>）。</summary>
    /// <param name="webrtcSessionId">WebRTC 会话 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<WebRtcSession?> GetSessionAsync(long webrtcSessionId, CancellationToken ct)
    {
        if (webrtcSessionId <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "rtc.invalid_session", $"WebRTC 会话 ID 非法：{webrtcSessionId}。"));
        }

        return await _sessions.GetAsync(webrtcSessionId, ct).ConfigureAwait(false);
    }

    /// <summary>获取某 WebRTC 会话的 RTP 流统计（会话不存在返回空集）。</summary>
    /// <param name="webrtcSessionId">WebRTC 会话 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<IReadOnlyList<RtpStreamStats>> GetStreamStatsAsync(long webrtcSessionId, CancellationToken ct)
    {
        var session = await GetSessionAsync(webrtcSessionId, ct).ConfigureAwait(false);
        if (session is null)
        {
            return [];
        }

        var undecrypted = session.Streams.Count(static stream => !stream.IsDecrypted);
        if (undecrypted > 0)
        {
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.RealtimeStreamUndecrypted, $"WebRTC 流未解密：{webrtcSessionId} 未解密 {undecrypted} 流"));
        }

        return session.Streams;
    }

    /// <summary>从 NSS Key Log 文件加载 SRTP 密钥（密钥内容不写日志；失败返回告警而非泄漏路径细节）。</summary>
    /// <param name="path">密钥文件路径。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<KeyLoadResult> LoadNssKeyLogFileAsync(string path, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new KeyLoadResult(0, 0, ["密钥文件路径为空。"]);
        }

        ct.ThrowIfCancellationRequested();
        if (!File.Exists(path))
        {
            var message = $"密钥文件不存在：{path}";
            LogKeyLoadFailed("NssKeyLog", message);
            ReportFault(FaultSeverity.Recoverable, "LoadNssKeyLogFile", new ErrorInfo(ErrorKind.NotFound, "rtc.keylog_not_found", message));
            return new KeyLoadResult(0, 0, [message]);
        }

        try
        {
            var loaded = await _keys.LoadNssKeyLogFileAsync(path, ct).ConfigureAwait(false);
            var warnings = loaded == 0 ? new List<string> { "文件中未找到合法的 SRTP_MASTER 行（格式：SRTP_MASTER <ssrc|*> <masterKeyBase64> <masterSaltBase64> [profile]）。" } : [];
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.RealtimeKeysLoaded, $"SRTP 密钥加载：加载 {loaded} 条，跳过 0"));
            return new KeyLoadResult(loaded, 0, warnings);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (NetLensException ex)
        {
            LogKeyLoadFailed("NssKeyLog", ex.Error.Message);
            ReportFault(FaultSeverity.Recoverable, "LoadNssKeyLogFile", ex.Error);
            return new KeyLoadResult(0, 0, [ex.Error.Message]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            var message = $"读取密钥文件失败：{ex.GetType().Name}";
            LogKeyLoadFailed("NssKeyLog", message);
            ReportFault(FaultSeverity.Recoverable, "LoadNssKeyLogFile", new ErrorInfo(ErrorKind.Storage, "rtc.keylog_read_failed", message));
            return new KeyLoadResult(0, 0, [message]);
        }
    }

    /// <summary>导入手工 SRTP 密钥材料（仅内存；材料内容不写日志）。</summary>
    /// <param name="material">密钥材料。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<KeyLoadResult> ImportKeyMaterialAsync(SrtpKeyMaterial material, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(material);
        ct.ThrowIfCancellationRequested();
        var validation = ValidateMaterial(material);
        if (validation is not null)
        {
            LogKeyLoadFailed("Manual", validation);
            return new KeyLoadResult(0, 1, [validation]);
        }

        try
        {
            await _keys.AddManualAsync(material, ct).ConfigureAwait(false);
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.RealtimeKeysLoaded, "SRTP 密钥加载：加载 1 条，跳过 0"));
            return new KeyLoadResult(1, 0, []);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (NetLensException ex)
        {
            LogKeyLoadFailed("Manual", ex.Error.Message);
            ReportFault(FaultSeverity.Recoverable, "ImportKeyMaterial", ex.Error);
            return new KeyLoadResult(0, 1, [ex.Error.Message]);
        }
    }

    /// <summary>清空全部已加载密钥。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task ClearKeysAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _keys.Clear();
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.RealtimeKeysLoaded, "SRTP 密钥清空：加载 0 条，跳过 0"));
        return Task.CompletedTask;
    }

    /// <summary>释放服务：退订领域事件。</summary>
    public void Dispose()
    {
        _subscription.Dispose();
        SessionUpdated = null;
    }

    private static string? ValidateMaterial(SrtpKeyMaterial material)
    {
        if (string.IsNullOrWhiteSpace(material.MasterKeyBase64))
        {
            return "主密钥（MasterKeyBase64）不能为空。";
        }

        if (string.IsNullOrWhiteSpace(material.MasterSaltBase64))
        {
            return "主盐（MasterSaltBase64）不能为空。";
        }

        if (!Convert.TryFromBase64String(material.MasterKeyBase64, new byte[material.MasterKeyBase64.Length], out _))
        {
            return "主密钥不是合法 Base64。";
        }

        if (!Convert.TryFromBase64String(material.MasterSaltBase64, new byte[material.MasterSaltBase64.Length], out _))
        {
            return "主盐不是合法 Base64。";
        }

        return null;
    }

    private ValueTask OnSessionUpdatedAsync(WebRtcSessionUpdatedEvent evt, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _log.Write(new LogEntry(
            _clock.UtcNow,
            LogLevel.Debug,
            Category,
            LogEvents.RealtimeSessionUpdated,
            $"WebRTC 会话更新：{evt.Session.Id} 流 {evt.Session.Streams.Count}"));
        var handlers = SessionUpdated;
        if (handlers is not null)
        {
            foreach (var handler in handlers.GetInvocationList().Cast<Action<WebRtcSessionUpdatedEvent>>())
            {
                try
                {
                    handler(evt);
                }
                catch (Exception ex)
                {
                    _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.RealtimeSessionUpdated, $"会话更新订阅者异常：{ex.GetType().Name}", ex));
                }
            }
        }

        return ValueTask.CompletedTask;
    }

    private void LogKeyLoadFailed(string source, string reason) =>
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Error, Category, LogEvents.RealtimeKeyLoadFailed, $"SRTP 密钥来源加载失败：{source} {reason}"));

    private void ReportFault(FaultSeverity severity, string operation, ErrorInfo error) =>
        _faults?.Report(new FaultEvent(
            Guid.NewGuid(),
            _clock.UtcNow,
            severity,
            "realtime",
            operation,
            error,
            UserVisible: false,
            UserMessage: error.Message,
            TraceId: Guid.Empty));
}
