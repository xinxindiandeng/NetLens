namespace NetLens.Services.WeChat;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Modules.WeChat;
using NetLens.Services.Query;

/// <summary>小程序流量命中（F325 的一部分）：把抓包事务按 Referer 归到某个小程序。</summary>
/// <param name="ExchangeId">事务 ID（会话内）。</param>
/// <param name="SessionId">所属抓包会话。</param>
/// <param name="AppId">小程序 appid（来自 Referer）。</param>
/// <param name="Version">小程序版本（Referer 第二段为纯数字时才有）。</param>
/// <param name="Method">请求方法。</param>
/// <param name="Url">请求 URL（scheme://host/path?query）。</param>
/// <param name="StatusCode">响应状态码（未抓到响应为 <c>null</c>）。</param>
/// <param name="Timestamp">请求时间。</param>
public sealed record MiniProgramTrafficHit(
    long ExchangeId,
    long SessionId,
    string AppId,
    int? Version,
    string Method,
    string Url,
    int? StatusCode,
    DateTimeOffset Timestamp)
{
    /// <summary>
    /// 由事务构造命中（F325）：只认 <c>servicewechat.com</c> Referer 且 appid 形态合法的事务；
    /// <paramref name="appId"/> 非空时还要求归属一致，否则返回 <c>null</c>。
    /// </summary>
    /// <param name="sessionId">所属会话。</param>
    /// <param name="exchange">抓包事务。</param>
    /// <param name="appId">限定 appid（可空 = 不过滤）。</param>
    public static MiniProgramTrafficHit? TryCreate(long sessionId, Exchange exchange, string? appId = null)
    {
        ArgumentNullException.ThrowIfNull(exchange);
        var owner = MiniProgramReferer.TryParse(exchange.Request.Headers.Get("Referer"));
        if (owner is null || (appId is not null && !string.Equals(owner.AppId, appId, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var request = exchange.Request;
        var query = request.QueryString ?? string.Empty;
        if (query.StartsWith('?'))
        {
            query = query[1..];
        }

        var path = string.IsNullOrEmpty(request.Path) ? "/" : request.Path;
        var url = $"{(string.IsNullOrWhiteSpace(request.Scheme) ? "http" : request.Scheme)}://{request.Host}{path}{(query.Length > 0 ? "?" + query : string.Empty)}";
        return new MiniProgramTrafficHit(
            exchange.Id,
            sessionId,
            owner.AppId,
            owner.Version,
            request.Method,
            url,
            exchange.Response?.StatusCode,
            exchange.Timing.StartedAt);
    }
}

/// <summary>
/// 小程序流量归属查询（F325 的一部分）：按会话读 HTTP 事务，用 Referer 判定归属；
/// 只读，不落库、不猜测无 Referer 的请求。
/// </summary>
public sealed class MiniProgramTrafficService
{
    private const int MaxSessions = 5;
    private const int MaxScanPerSession = 2000;

    private readonly TrafficQueryService _query;
    private readonly ISessionStore _store;

    /// <summary>构造服务。</summary>
    /// <param name="query">流量查询服务（事务读取唯一入口）。</param>
    /// <param name="store">会话存储（用于定位会话）。</param>
    public MiniProgramTrafficService(TrafficQueryService query, ISessionStore store)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(store);
        _query = query;
        _store = store;
    }

    /// <summary>
    /// 在指定会话（为空时取最近 5 个会话）里找归属到小程序的事务；按时间倒序返回，最多 <paramref name="maxHits"/> 条。
    /// </summary>
    /// <param name="sessionId">会话 ID（可空 = 最近会话）。</param>
    /// <param name="appId">限定 appid（可空 = 所有小程序）。</param>
    /// <param name="maxHits">最多返回条数。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<IReadOnlyList<MiniProgramTrafficHit>> FindAsync(
        long? sessionId,
        string? appId,
        int maxHits = 50,
        CancellationToken ct = default)
    {
        var limit = maxHits <= 0 ? 50 : maxHits;
        var hits = new List<MiniProgramTrafficHit>();
        foreach (var session in await ResolveSessionsAsync(sessionId, ct).ConfigureAwait(false))
        {
            await foreach (var exchange in _query.QueryExchangesAsync(new ExchangeQuery(session.Id, MaxLimit: MaxScanPerSession), ct).ConfigureAwait(false))
            {
                if (MiniProgramTrafficHit.TryCreate(session.Id, exchange, appId) is { } hit)
                {
                    hits.Add(hit);
                }
            }
        }

        return [.. hits.OrderByDescending(hit => hit.Timestamp).Take(limit)];
    }

    private async Task<IReadOnlyList<SessionInfo>> ResolveSessionsAsync(long? sessionId, CancellationToken ct)
    {
        if (sessionId is { } id)
        {
            var session = await _query.GetSessionAsync(id, ct).ConfigureAwait(false);
            return session is null ? [] : [session];
        }

        var sessions = await _store.ListSessionsAsync(ct).ConfigureAwait(false);
        return [.. sessions.OrderByDescending(session => session.StartedAt).Take(MaxSessions)];
    }
}
