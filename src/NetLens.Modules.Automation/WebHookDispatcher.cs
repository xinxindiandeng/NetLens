namespace NetLens.Modules.Automation;

using System.Net.Http;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>
/// WebHook 分发器（M21）：启动即取得 WebHook 接管权；回调默认 2 秒超时、每目标并发 ≤ 4、每秒配额；
/// 失败 / 超时 / 协议非法按 fail-open 记录 <c>HOK-200x</c> 并计数，不向调用方抛异常。
/// </summary>
public sealed class WebHookDispatcher : IWebHookDispatcher, IDisposable
{
    private const string Category = "Automation.WebHook";
    private const string SamplePayload = "{\"event\":\"netlens.webhook.test\",\"source\":\"NetLens\"}";

    private readonly object _sync = new();
    private readonly IClock _clock;
    private readonly ILogSink _log;
    private readonly IAutomationGate _gate;
    private readonly AutomationBudget _budget;
    private readonly HttpClient? _httpClient;
    private readonly TimeSpan _timeout;
    private readonly SemaphoreSlim _inFlight = new(4, 4);
    private bool _running;
    private string _targetUrl = string.Empty;
    private int _success;
    private int _failure;
    private int _dropped;

    /// <summary>构造 WebHook 分发器。</summary>
    /// <param name="clock">时钟。</param>
    /// <param name="log">日志（写 <c>HOK-1001</c> / <c>HOK-200x</c>）。</param>
    /// <param name="gate">自动化互斥门。</param>
    /// <param name="budget">每秒配额。</param>
    /// <param name="httpClient">可注入 HTTP 客户端（测试用）。</param>
    /// <param name="timeout">回调超时（缺省 2 秒）。</param>
    public WebHookDispatcher(
        IClock clock,
        ILogSink log,
        IAutomationGate gate,
        AutomationBudget budget,
        HttpClient? httpClient = null,
        TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(budget);
        _clock = clock;
        _log = log;
        _gate = gate;
        _budget = budget;
        _httpClient = httpClient;
        _timeout = timeout ?? TimeSpan.FromSeconds(2);
    }

    /// <inheritdoc />
    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                return _running;
            }
        }
    }

    /// <inheritdoc />
    public string TargetUrl
    {
        get
        {
            lock (_sync)
            {
                return _targetUrl;
            }
        }
    }

    /// <summary>成功回调数。</summary>
    public int SuccessCount
    {
        get
        {
            lock (_sync)
            {
                return _success;
            }
        }
    }

    /// <summary>失败回调数。</summary>
    public int FailureCount
    {
        get
        {
            lock (_sync)
            {
                return _failure;
            }
        }
    }

    /// <summary>因未启动 / 配额 / 并发上限丢弃的回调数。</summary>
    public int DroppedCount
    {
        get
        {
            lock (_sync)
            {
                return _dropped;
            }
        }
    }

    /// <inheritdoc />
    public WebHookStats Stats
    {
        get
        {
            lock (_sync)
            {
                return new WebHookStats(_success, _failure, _dropped);
            }
        }
    }

    /// <inheritdoc />
    public Task StartAsync(string targetUrl, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var uri = AutomationHttp.NormalizeUrl(targetUrl, "WebHook 目标地址");
        lock (_sync)
        {
            if (_running)
            {
                throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "automation.already_running", "WebHook 服务已在运行。"));
            }
        }

        if (!_gate.Acquire(AutomationDomain.WebHook, out var error))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "automation.domain_conflict", error ?? "WebHook 无法取得接管权。"));
        }

        lock (_sync)
        {
            _running = true;
            _targetUrl = uri.ToString();
            _success = 0;
            _failure = 0;
            _dropped = 0;
        }

        Log(LogLevel.Info, LogEvents.WebHookStateChanged, $"WebHook 服务启动：{AutomationHttp.SafeTarget(uri)}");
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        bool stopped;
        lock (_sync)
        {
            stopped = _running;
            _running = false;
            _targetUrl = string.Empty;
        }

        if (stopped)
        {
            _gate.Release(AutomationDomain.WebHook);
            Log(LogLevel.Info, LogEvents.WebHookStateChanged, "WebHook 服务停止");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<AutomationDispatchResult> TestAsync(string targetUrl, CancellationToken ct = default)
    {
        var uri = AutomationHttp.NormalizeUrl(targetUrl, "WebHook 目标地址");
        var result = await AutomationHttp.PostJsonAsync(_httpClient, uri, SamplePayload, _timeout, ct).ConfigureAwait(false);
        if (!result.Ok)
        {
            Log(LogLevel.Warn, LogEvents.WebHookTargetFailed, $"WebHook 测试回调失败：{AutomationHttp.SafeTarget(uri)} {result.Message}");
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<AutomationDispatchResult> NotifyAsync(string payloadJson, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        string target;
        lock (_sync)
        {
            if (!_running)
            {
                return new AutomationDispatchResult(false, 0, "WebHook 未启动，未发送回调。", 0);
            }

            target = _targetUrl;
        }

        if (!IsJson(payloadJson))
        {
            lock (_sync)
            {
                _dropped++;
            }

            Log(LogLevel.Warn, LogEvents.WebHookProtocolInvalid, "WebHook 回调载荷不是合法 JSON，已丢弃。");
            return new AutomationDispatchResult(false, 0, "回调载荷不是合法 JSON。", 0);
        }

        if (!_budget.TryConsume())
        {
            lock (_sync)
            {
                _dropped++;
            }

            Log(LogLevel.Warn, LogEvents.WebHookBudgetExceeded, $"WebHook 超出每秒配额（{_budget.MaxPerSecond}），已丢弃回调。");
            return new AutomationDispatchResult(false, 0, "超出每秒回调配额，已丢弃。", 0);
        }

        if (!_inFlight.Wait(0, ct))
        {
            lock (_sync)
            {
                _dropped++;
            }

            Log(LogLevel.Warn, LogEvents.WebHookBudgetExceeded, "WebHook 并发回调已达上限 4，已丢弃。");
            return new AutomationDispatchResult(false, 0, "并发回调已达上限 4，已丢弃。", 0);
        }

        try
        {
            var uri = new Uri(target);
            var result = await AutomationHttp.PostJsonAsync(_httpClient, uri, payloadJson, _timeout, ct).ConfigureAwait(false);
            lock (_sync)
            {
                if (result.Ok)
                {
                    _success++;
                }
                else
                {
                    _failure++;
                }
            }

            if (!result.Ok)
            {
                Log(LogLevel.Warn, LogEvents.WebHookTargetFailed, $"WebHook 回调失败：{AutomationHttp.SafeTarget(uri)} {result.Message}");
            }

            return result;
        }
        finally
        {
            _inFlight.Release();
        }
    }

    /// <inheritdoc />
    public async Task<AutomationDecision> DecideAsync(string payloadJson, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        string target;
        lock (_sync)
        {
            if (!_running)
            {
                return AutomationDecision.Fallback("WebHook 未启动。");
            }

            target = _targetUrl;
        }

        if (!IsJson(payloadJson))
        {
            lock (_sync)
            {
                _dropped++;
            }

            Log(LogLevel.Warn, LogEvents.WebHookProtocolInvalid, "WebHook 决策请求不是合法 JSON，已回落内置规则。");
            return AutomationDecision.Fallback("决策请求不是合法 JSON。");
        }

        if (!_budget.TryConsume())
        {
            lock (_sync)
            {
                _dropped++;
            }

            Log(LogLevel.Warn, LogEvents.WebHookBudgetExceeded, $"WebHook 超出每秒配额（{_budget.MaxPerSecond}），决策回落内置规则。");
            return AutomationDecision.Fallback("超出每秒配额。");
        }

        if (!_inFlight.Wait(0, ct))
        {
            lock (_sync)
            {
                _dropped++;
            }

            Log(LogLevel.Warn, LogEvents.WebHookBudgetExceeded, "WebHook 并发决策已达上限 4，已回落内置规则。");
            return AutomationDecision.Fallback("并发决策已达上限 4。");
        }

        try
        {
            var uri = new Uri(target);
            var (result, body) = await AutomationHttp
                .PostJsonForBodyAsync(_httpClient, uri, payloadJson, _timeout, ct)
                .ConfigureAwait(false);
            lock (_sync)
            {
                if (result.Ok)
                {
                    _success++;
                }
                else
                {
                    _failure++;
                }
            }

            if (!result.Ok)
            {
                Log(LogLevel.Warn, LogEvents.WebHookTargetFailed, $"WebHook 决策失败：{AutomationHttp.SafeTarget(uri)} {result.Message}");
                Log(LogLevel.Warn, LogEvents.RuleWebHookFallback, $"WebHook 决策回落内置规则：{result.Message}");
                return AutomationDecision.Fallback(result.Message, result.StatusCode);
            }

            if (ParseDecision(body) is { } decision)
            {
                return decision;
            }

            Log(LogLevel.Warn, LogEvents.RuleWebHookFallback, "WebHook 决策响应无法识别（需 {\"decision\":\"allow|deny\"}），回落内置规则。");
            return AutomationDecision.Fallback("决策响应无法识别。", result.StatusCode);
        }
        finally
        {
            _inFlight.Release();
        }
    }

    /// <summary>解析 <c>{"decision":"allow|deny","reason":"..."}</c>；无法识别返回 null。</summary>
    private static AutomationDecision? ParseDecision(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("decision", out var node)
                || node.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var reason = root.TryGetProperty("reason", out var reasonNode) && reasonNode.ValueKind == JsonValueKind.String
                ? reasonNode.GetString() ?? "外部决策"
                : "外部决策";
            return node.GetString()?.Trim().ToLowerInvariant() switch
            {
                "allow" => new AutomationDecision(AutomationDecisionKind.Allow, reason),
                "deny" => new AutomationDecision(AutomationDecisionKind.Deny, reason),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>释放并发信号量。</summary>
    public void Dispose() => _inFlight.Dispose();

    private static bool IsJson(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return false;
        }

        try
        {
            using var _ = JsonDocument.Parse(payload);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private void Log(LogLevel level, string eventId, string message) =>
        _log.Write(new LogEntry(_clock.UtcNow, level, Category, eventId, message));
}
