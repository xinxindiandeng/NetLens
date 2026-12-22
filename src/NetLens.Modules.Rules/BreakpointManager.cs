namespace NetLens.Modules.Rules;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 断点管理器（内存）：每个等待中的断点对应一个未完成决议；放行/中止由 <see cref="ResumeAsync"/> /
/// <see cref="AbortAsync"/> 触发，超时自动以 <see cref="BreakpointVerdict.Timeout"/> 放行原请求（记 RUL-2003）。
/// </summary>
public sealed class BreakpointManager : IBreakpointController
{
    private const string Category = "NetLens.Modules.Rules.BreakpointManager";

    private readonly BreakpointSettings _settings;
    private readonly ILogSink _log;
    private readonly IClock _clock;
    private readonly object _gate = new();
    private readonly Dictionary<Guid, Pending> _pending = [];

    /// <summary>构造断点管理器。</summary>
    /// <param name="settings">设置（空则默认 5 分钟超时、最多 32 个等待断点）。</param>
    /// <param name="log">日志落点（可选）。</param>
    /// <param name="clock">时钟（可选）。</param>
    public BreakpointManager(BreakpointSettings? settings = null, ILogSink? log = null, IClock? clock = null)
    {
        _settings = settings ?? new BreakpointSettings();
        if (_settings.AutoResume <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(settings), "断点自动放行超时必须大于 0。");
        }

        if (_settings.MaxPaused is < 1 or > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(settings), "最大等待断点数必须在 1–4096 之间。");
        }

        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <inheritdoc />
    public IReadOnlyList<BreakpointSession> Active
    {
        get
        {
            lock (_gate)
            {
                return _pending.Values.Select(static pending => pending.Session).ToArray();
            }
        }
    }

    /// <inheritdoc />
    public async Task<BreakpointDecision> WaitAsync(BreakpointRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(request.Phase))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "rule.breakpoint_invalid", "断点阶段不能为空。"));
        }

        if (string.IsNullOrWhiteSpace(request.Summary))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "rule.breakpoint_invalid", "断点摘要不能为空。"));
        }

        var autoResume = request.AutoResumeAfter ?? _settings.AutoResume;
        if (autoResume <= TimeSpan.Zero)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "rule.breakpoint_invalid", "断点自动放行超时必须大于 0。"));
        }

        var pauseId = Guid.NewGuid();
        var session = new BreakpointSession(pauseId, request.Phase, request.Summary, _clock.UtcNow, autoResume, request.RuleId);
        var completion = new TaskCompletionSource<BreakpointDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pending = new Pending(session, completion, delayCts);
        lock (_gate)
        {
            if (_pending.Count >= _settings.MaxPaused)
            {
                delayCts.Dispose();
                throw new NetLensException(new ErrorInfo(
                    ErrorKind.Validation,
                    "rule.breakpoint_limit",
                    $"断点等待数已达上限（{_settings.MaxPaused}），请先放行或中止已有断点。"));
            }

            _pending[pauseId] = pending;
        }

        try
        {
            var delay = Task.Delay(autoResume, delayCts.Token);
            var winner = await Task.WhenAny(completion.Task, delay).ConfigureAwait(false);
            BreakpointDecision decision;
            if (ReferenceEquals(winner, completion.Task))
            {
                decision = await completion.Task.ConfigureAwait(false);
            }
            else if (completion.Task.IsCompleted)
            {
                decision = await completion.Task.ConfigureAwait(false);
            }
            else
            {
                ct.ThrowIfCancellationRequested();
                var timeout = new BreakpointDecision(pauseId, BreakpointVerdict.Timeout, null, _clock.UtcNow);
                if (completion.TrySetResult(timeout))
                {
                    decision = timeout;
                    _log.Write(new LogEntry(
                        _clock.UtcNow,
                        LogLevel.Warn,
                        Category,
                        LogEvents.RuleBreakpointTimeout,
                        $"断点等待超时自动放行：{pauseId}"));
                }
                else
                {
                    decision = await completion.Task.ConfigureAwait(false);
                }
            }

            return decision;
        }
        finally
        {
            lock (_gate)
            {
                if (_pending.TryGetValue(pauseId, out var current) && ReferenceEquals(current, pending))
                {
                    _pending.Remove(pauseId);
                }
            }

            delayCts.Dispose();
        }
    }

    /// <inheritdoc />
    public Task ResumeAsync(Guid pauseId, BreakpointEdit? edit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return ResolveAsync(pauseId, new BreakpointDecision(pauseId, BreakpointVerdict.Resume, edit, _clock.UtcNow));
    }

    /// <inheritdoc />
    public Task AbortAsync(Guid pauseId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return ResolveAsync(pauseId, new BreakpointDecision(pauseId, BreakpointVerdict.Abort, null, _clock.UtcNow));
    }

    private Task ResolveAsync(Guid pauseId, BreakpointDecision decision)
    {
        Pending? pending;
        lock (_gate)
        {
            if (!_pending.Remove(pauseId, out pending))
            {
                pending = null;
            }
        }

        if (pending is null)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.NotFound,
                "app.rule.breakpoint_not_found",
                $"断点暂停不存在或已结束：{pauseId}。"));
        }

        pending.Completion.TrySetResult(decision);
        CancelDelay(pending);
        return Task.CompletedTask;
    }

    private static void CancelDelay(Pending pending)
    {
        try
        {
            pending.DelayCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 等待流程已结束并释放令牌源：忽略。
        }
    }

    private sealed record Pending(
        BreakpointSession Session,
        TaskCompletionSource<BreakpointDecision> Completion,
        CancellationTokenSource DelayCts);
}
