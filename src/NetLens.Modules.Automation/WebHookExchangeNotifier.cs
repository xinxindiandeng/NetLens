namespace NetLens.Modules.Automation;

using System.Text.Json;
using NetLens.Kernel.Boundary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;

/// <summary>
/// 交换事件回调（F74 / M21）：包装宿主 <see cref="IExchangeSink"/>，在事务批落库成功后把同批事务摘要
/// 以 <c>netlens.webhook.exchange</c> 事件回调给 WebHook 目标——按批回调（不再逐条），每批最多发一次外发请求。
/// </summary>
/// <remarks>
/// 代理转发链路不受影响：先 <c>await</c> 宿主提交（落库语义不变），再后台外发（不等待结果、异常隔离）；
/// WebHook 未运行时零外发；同时在途外发数达 <see cref="MaxInFlight"/> 时丢弃本批并计入 <see cref="Skipped"/>。
/// 传入 <see cref="WebHookRuleEngine"/> 时只外发命中启用规则的事务（F268 规则匹配，未配置规则时仍全量外发）。
/// HTTPS 解密（MITM）内 HTTP/2 事务同样经此路径，因此解密流量的事件回调与明文转发共用一条链路。
/// 每秒配额、超时与失败计数由 <see cref="IWebHookDispatcher"/> 统一负责（<c>HOK-2003</c> 丢弃 / <c>HOK-2002</c> 失败）。
/// </remarks>
public sealed class WebHookExchangeNotifier : IExchangeSink
{
    /// <summary>回调事件名（载荷 <c>event</c> 字段）。</summary>
    public const string EventName = "netlens.webhook.exchange";

    private const string Category = "Automation.WebHookExchange";

    /// <summary>同时在途的外发批上限（超出丢弃本批，保证代理侧不被外发拖慢）。</summary>
    public const int MaxInFlight = 16;

    private readonly IExchangeSink _inner;
    private readonly IWebHookDispatcher _webHook;
    private readonly WebHookRuleEngine? _rules;
    private readonly ModuleLogContext _log;
    private int _inFlight;
    private long _notified;
    private long _skipped;

    /// <summary>构造交换事件回调包装器。</summary>
    /// <param name="inner">宿主交换接收器（批大小与刷新间隔沿用其默认成员）。</param>
    /// <param name="webHook">WebHook 分发器。</param>
    /// <param name="log">日志落点（可选）。</param>
    /// <param name="rules">可选的规则匹配引擎（提供时只外发命中启用规则的事务）。</param>
    public WebHookExchangeNotifier(IExchangeSink inner, IWebHookDispatcher webHook, ILogSink? log = null, WebHookRuleEngine? rules = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(webHook);
        _inner = inner;
        _webHook = webHook;
        _log = new ModuleLogContext(log ?? NullLogSink.Instance, "M21", Category);
        _rules = rules;
    }

    /// <inheritdoc />
    public int BatchSize => _inner.BatchSize;

    /// <inheritdoc />
    public TimeSpan FlushInterval => _inner.FlushInterval;

    /// <summary>已成功外发的事件批数。</summary>
    public long Notified => Interlocked.Read(ref _notified);

    /// <summary>因未运行 / 在途上限 / 外发失败被跳过或丢弃的事件批数。</summary>
    public long Skipped => Interlocked.Read(ref _skipped);

    /// <inheritdoc />
    public ValueTask SubmitAsync(IReadOnlyList<Exchange> exchanges, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(exchanges);
        var submit = _inner.SubmitAsync(exchanges, ct);
        if (exchanges.Count == 0 || !_webHook.IsRunning)
        {
            return submit;
        }

        // 规则匹配：只外发命中启用规则的事务；本批无命中不算丢弃（不计 Skipped）。
        var matched = _rules?.Filter(exchanges) ?? exchanges;
        if (matched.Count == 0)
        {
            return submit;
        }

        return SubmitAndNotifyAsync(submit, matched);
    }

    /// <inheritdoc />
    public ValueTask SubmitWebSocketMessagesAsync(long exchangeId, IReadOnlyList<WebSocketMessage> messages, CancellationToken ct) =>
        _inner.SubmitWebSocketMessagesAsync(exchangeId, messages, ct);

    private async ValueTask SubmitAndNotifyAsync(ValueTask submit, IReadOnlyList<Exchange> exchanges)
    {
        await submit.ConfigureAwait(false);
        if (Interlocked.Increment(ref _inFlight) > MaxInFlight)
        {
            Interlocked.Decrement(ref _inFlight);
            Interlocked.Increment(ref _skipped);
            return;
        }

        _ = SendAsync(exchanges);
    }

    private async Task SendAsync(IReadOnlyList<Exchange> exchanges)
    {
        try
        {
            var result = await _webHook.NotifyAsync(BuildPayload(exchanges)).ConfigureAwait(false);
            if (result.Ok)
            {
                Interlocked.Increment(ref _notified);
            }
            else
            {
                Interlocked.Increment(ref _skipped);
            }
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _skipped);
            _log.Warn(LogEvents.WebHookTargetFailed, $"交换事件回调异常：{ex.GetType().Name}");
        }
        finally
        {
            Interlocked.Decrement(ref _inFlight);
        }
    }

    // 载荷只含事务摘要（方法 / URL / 主机 / 路径 / 查询串 / 状态码），不外发请求头与正文。
    private static string BuildPayload(IReadOnlyList<Exchange> exchanges)
    {
        var items = new object[exchanges.Count];
        for (var i = 0; i < exchanges.Count; i++)
        {
            var exchange = exchanges[i];
            items[i] = new
            {
                id = exchange.Id,
                protocol = exchange.Protocol,
                method = exchange.Request.Method,
                url = exchange.Request.Url.ToString(),
                host = exchange.Request.Host,
                path = exchange.Request.Path,
                query = exchange.Request.QueryString,
                status = exchange.Response?.StatusCode,
            };
        }

        return JsonSerializer.Serialize(new { @event = EventName, count = items.Length, exchanges = items });
    }
}
