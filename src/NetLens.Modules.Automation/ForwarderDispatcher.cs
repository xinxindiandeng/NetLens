namespace NetLens.Modules.Automation;

using System.Net.Http;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>
/// 转发器分发器（M21）：启动即取得转发器接管权；有界队列（默认 10000）、并发 1–16、队满丢弃并计数（<c>FWD-2002</c>）、
/// 目标连续失败 3 次熔断 30 秒（<c>FWD-2003</c>）；入队非阻塞，不向调用方抛异常。
/// </summary>
public sealed class ForwarderDispatcher : IForwarderDispatcher
{
    private const string Category = "Automation.Forwarder";
    private const string SamplePayload = "{\"event\":\"netlens.forwarder.test\",\"source\":\"NetLens\"}";
    private const int FailureThreshold = 3;

    private readonly object _sync = new();
    private readonly IClock _clock;
    private readonly ILogSink _log;
    private readonly IAutomationGate _gate;
    private readonly HttpClient? _httpClient;
    private readonly TimeSpan _timeout;
    private readonly Queue<string> _queue = new();
    private bool _running;
    private string _targetUrl = string.Empty;
    private int _concurrency = 4;
    private int _queueCapacity = 10000;
    private int _sent;
    private int _failed;
    private int _dropped;
    private int _queueDropped;
    private int _consecutiveFailures;
    private DateTimeOffset _circuitOpenUntil;

    /// <summary>构造转发器分发器。</summary>
    /// <param name="clock">时钟。</param>
    /// <param name="log">日志（写 <c>FWD-1001</c> / <c>FWD-200x</c>）。</param>
    /// <param name="gate">自动化互斥门。</param>
    /// <param name="httpClient">可注入 HTTP 客户端（测试用）。</param>
    /// <param name="timeout">单次转发超时（缺省 5 秒）。</param>
    public ForwarderDispatcher(
        IClock clock,
        ILogSink log,
        IAutomationGate gate,
        HttpClient? httpClient = null,
        TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(gate);
        _clock = clock;
        _log = log;
        _gate = gate;
        _httpClient = httpClient;
        _timeout = timeout ?? TimeSpan.FromSeconds(5);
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

    /// <inheritdoc />
    public ForwarderStats Stats
    {
        get
        {
            lock (_sync)
            {
                return new ForwarderStats(_queue.Count, _sent, _failed, _dropped, IsCircuitOpenCore());
            }
        }
    }

    /// <summary>当前并发上限。</summary>
    public int Concurrency
    {
        get
        {
            lock (_sync)
            {
                return _concurrency;
            }
        }
    }

    /// <summary>当前队列上限。</summary>
    public int QueueCapacity
    {
        get
        {
            lock (_sync)
            {
                return _queueCapacity;
            }
        }
    }

    /// <inheritdoc />
    public Task StartAsync(string targetUrl, int concurrency, int queueCapacity, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var uri = AutomationHttp.NormalizeUrl(targetUrl, "转发目标地址");
        if (concurrency is < 1 or > 16)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "automation.invalid_concurrency", "并发数必须在 1–16 之间。"));
        }

        if (queueCapacity is < 1 or > 100000)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "automation.invalid_queue_capacity", "队列上限必须在 1–100000 之间。"));
        }

        lock (_sync)
        {
            if (_running)
            {
                throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "automation.already_running", "转发器已在运行。"));
            }
        }

        if (!_gate.Acquire(AutomationDomain.Forwarder, out var error))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "automation.domain_conflict", error ?? "转发器无法取得接管权。"));
        }

        lock (_sync)
        {
            _running = true;
            _targetUrl = uri.ToString();
            _concurrency = concurrency;
            _queueCapacity = queueCapacity;
            _queue.Clear();
            _sent = 0;
            _failed = 0;
            _dropped = 0;
            _queueDropped = 0;
            _consecutiveFailures = 0;
            _circuitOpenUntil = default;
        }

        Log(LogLevel.Info, LogEvents.ForwarderStateChanged, $"转发器启动：{AutomationHttp.SafeTarget(uri)} 并发 {concurrency} 队列 {queueCapacity}");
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
            _queue.Clear();
        }

        if (stopped)
        {
            _gate.Release(AutomationDomain.Forwarder);
            Log(LogLevel.Info, LogEvents.ForwarderStateChanged, "转发器停止");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<AutomationDispatchResult> TestAsync(string targetUrl, CancellationToken ct = default)
    {
        var uri = AutomationHttp.NormalizeUrl(targetUrl, "转发目标地址");
        var result = await AutomationHttp.PostJsonAsync(_httpClient, uri, SamplePayload, _timeout, ct).ConfigureAwait(false);
        if (!result.Ok)
        {
            Log(LogLevel.Warn, LogEvents.ForwarderTargetFailed, $"转发器测试失败：{AutomationHttp.SafeTarget(uri)} {result.Message}");
        }

        return result;
    }

    /// <inheritdoc />
    public bool Enqueue(string payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson) || !IsJson(payloadJson))
        {
            lock (_sync)
            {
                _dropped++;
            }

            Log(LogLevel.Warn, LogEvents.ForwarderTargetFailed, "转发载荷不是合法 JSON，已丢弃。");
            return false;
        }

        var logQueueFull = false;
        var capacity = 0;
        var dropped = 0;
        lock (_sync)
        {
            if (!_running || IsCircuitOpenCore())
            {
                _dropped++;
                return false;
            }

            if (_queue.Count >= _queueCapacity)
            {
                _dropped++;
                _queueDropped++;
                if (_queueDropped == 1 || _queueDropped % 100 == 0)
                {
                    logQueueFull = true;
                    capacity = _queueCapacity;
                    dropped = _dropped;
                }
            }
            else
            {
                _queue.Enqueue(payloadJson);
                return true;
            }
        }

        if (logQueueFull)
        {
            Log(LogLevel.Warn, LogEvents.ForwarderQueueDropped, $"转发队列已满（上限 {capacity}），累计丢弃 {dropped} 条。");
        }

        return false;
    }

    /// <inheritdoc />
    public async Task FlushAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        List<string> items;
        int concurrency;
        string target;
        lock (_sync)
        {
            if (_queue.Count == 0)
            {
                return;
            }

            items = [.. _queue];
            _queue.Clear();
            concurrency = _concurrency;
            target = _targetUrl;
        }

        if (string.IsNullOrEmpty(target))
        {
            lock (_sync)
            {
                _dropped += items.Count;
            }

            return;
        }

        var uri = new Uri(target);
        await Parallel.ForEachAsync(
            items,
            new ParallelOptions { MaxDegreeOfParallelism = concurrency, CancellationToken = ct },
            async (payload, token) => await SendOneAsync(uri, payload, token).ConfigureAwait(false)).ConfigureAwait(false);
    }

    private async Task SendOneAsync(Uri uri, string payloadJson, CancellationToken ct)
    {
        lock (_sync)
        {
            if (!_running || IsCircuitOpenCore())
            {
                _dropped++;
                return;
            }
        }

        var result = await AutomationHttp.PostJsonAsync(_httpClient, uri, payloadJson, _timeout, ct).ConfigureAwait(false);
        var opened = false;
        lock (_sync)
        {
            if (result.Ok)
            {
                _sent++;
                _consecutiveFailures = 0;
                return;
            }

            _failed++;
            _consecutiveFailures++;
            if (_consecutiveFailures >= FailureThreshold && !IsCircuitOpenCore())
            {
                _circuitOpenUntil = _clock.UtcNow.AddSeconds(30);
                opened = true;
            }
        }

        if (opened)
        {
            Log(LogLevel.Warn, LogEvents.ForwarderCircuitOpen, $"转发目标连续失败 {FailureThreshold} 次，熔断 30 秒：{AutomationHttp.SafeTarget(uri)}");
        }

        Log(LogLevel.Warn, LogEvents.ForwarderTargetFailed, $"转发失败：{AutomationHttp.SafeTarget(uri)} {result.Message}");
    }

    private bool IsCircuitOpenCore() => _clock.UtcNow < _circuitOpenUntil;

    private static bool IsJson(string payload)
    {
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
