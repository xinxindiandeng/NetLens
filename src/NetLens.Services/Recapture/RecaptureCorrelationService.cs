namespace NetLens.Services.Recapture;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 回抓关联服务（主文档 §5 <c>RecaptureCorrelationService</c>）：回抓期望登记/解除/过期清扫、候选匹配、写回抓边与节点、发布事件。
/// 期望为内存态；匹配算法由 <see cref="ILineageMatcher"/> 提供。
/// </summary>
public sealed partial class RecaptureCorrelationService
{
    private const string Category = "NetLens.Services.Recapture.RecaptureCorrelationService";
    private const int DefaultMaxActiveWatches = 64;

    private readonly ILineageMatcher _matcher;
    private readonly ILineageStore _store;
    private readonly ISessionStore _sessions;
    private readonly IEventBus? _events;
    private readonly IClock _clock;
    private readonly ILogSink _log;
    private readonly IFaultReporter? _faults;
    private readonly int _maxActiveWatches;
    private readonly object _gate = new();
    private readonly List<RecaptureExpectation> _watches = [];
    private readonly Dictionary<Guid, int> _matchCounts = [];
    private int _totalArmed;
    private int _totalMatched;
    private int _totalExpired;
    private int _totalRejected;
    private int _totalAmbiguous;

    public RecaptureCorrelationService(
        ILineageMatcher matcher,
        ILineageStore store,
        ISessionStore sessions,
        IEventBus? events = null,
        IClock? clock = null,
        ILogSink? log = null,
        IFaultReporter? faults = null,
        int maxActiveWatches = DefaultMaxActiveWatches)
    {
        ArgumentNullException.ThrowIfNull(matcher);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(sessions);
        if (maxActiveWatches <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxActiveWatches), maxActiveWatches, "Max active watches must be positive.");
        }

        _matcher = matcher;
        _store = store;
        _sessions = sessions;
        _events = events;
        _clock = clock ?? SystemClock.Instance;
        _log = log ?? NullLogSink.Instance;
        _faults = faults;
        _maxActiveWatches = maxActiveWatches;
    }

    /// <summary>当前活跃期望快照。</summary>
    public IReadOnlyList<RecaptureExpectation> ActiveWatches
    {
        get
        {
            lock (_gate)
            {
                return _watches.ToArray();
            }
        }
    }

    /// <summary>回抓期望计数快照。</summary>
    public RecaptureWatchMetrics Metrics
    {
        get
        {
            lock (_gate)
            {
                return new RecaptureWatchMetrics(_watches.Count, _totalArmed, _totalMatched, _totalExpired, _totalRejected, _totalAmbiguous);
            }
        }
    }

    /// <summary>登记回抓期望，返回期望 ID。</summary>
    public Task<Guid> ArmWatchAsync(RecaptureExpectation expectation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(expectation);
        ct.ThrowIfCancellationRequested();
        ValidateExpectation(expectation);
        var now = _clock.UtcNow;
        if (expectation.ExpiresAt <= now)
        {
            throw Invalid("Recapture window already expired.");
        }

        var item = expectation.Id == Guid.Empty ? expectation with { Id = Guid.NewGuid() } : expectation;
        lock (_gate)
        {
            if (_watches.Count >= _maxActiveWatches)
            {
                _totalRejected++;
                _log.Write(new LogEntry(
                    now,
                    LogLevel.Warn,
                    Category,
                    LogEvents.RecaptureAmbiguous,
                    $"Active recapture watches reached limit {_maxActiveWatches}."));
                throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "recapture.watch_limit", "Active recapture watches limit reached."));
            }

            _watches.Add(item);
            _totalArmed++;
        }

        _log.Write(new LogEntry(
            now,
            LogLevel.Info,
            Category,
            LogEvents.LineageWatchArmed,
            $"Recapture watch armed: lineage={item.LineageId} target={item.Target} policy={item.Policy}"));
        return Task.FromResult(item.Id);
    }

    /// <summary>解除指定期望。</summary>
    public void Disarm(Guid expectationId)
    {
        lock (_gate)
        {
            _watches.RemoveAll(item => item.Id == expectationId);
            _matchCounts.Remove(expectationId);
        }
    }

    /// <summary>解除指定轨迹的全部活跃期望，返回解除数量。</summary>
    public int DisarmLineage(Guid lineageId)
    {
        lock (_gate)
        {
            var removed = _watches.RemoveAll(item => item.LineageId == lineageId);
            if (removed > 0)
            {
                var ids = new List<Guid>();
                foreach (var pair in _matchCounts)
                {
                    ids.Add(pair.Key);
                }

                foreach (var id in ids)
                {
                    _matchCounts.Remove(id);
                }
            }

            return removed;
        }
    }

    private static void ValidateExpectation(RecaptureExpectation expectation)
    {
        if (expectation.ExpectedLength < 0 ||
            expectation.LengthTolerance < 0 || expectation.LengthTolerance > 1 ||
            expectation.MinConfidence < 0 || expectation.MinConfidence > 1 ||
            expectation.MaxMatches <= 0 || expectation.ExpiresAt <= expectation.NotBefore)
        {
            throw Invalid("Recapture expectation is invalid.");
        }
    }

    private static NetLensException Invalid(string message) =>
        new(new ErrorInfo(ErrorKind.Validation, "recapture.invalid_expectation", message));
}
