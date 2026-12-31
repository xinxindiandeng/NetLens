namespace NetLens.Modules.Proxy;

using System.Globalization;
using System.Text;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>WebHook 外部决策闸结果（F74）：放行（内置规则让位）/ 拒绝（直接阻断）/ 回落内置规则。</summary>
internal enum WebHookGateVerdict
{
    /// <summary>不适用或回落：按既有的直接回包与重写链路继续处理（fail-open）。</summary>
    PassThrough,

    /// <summary>外部放行：WebHook 接管请求域，内置拦截/改写规则在该域让位，直接转发。</summary>
    Allowed,

    /// <summary>外部拒绝：直接回 403 阻断，不建立上游连接。</summary>
    Denied,
}

/// <summary>
/// 转发侧规则应用：把 HTTP/1 明文转发请求接入 <see cref="IRewriteEngine"/>（P4 规则真正生效于代理链路）。
/// <para>
/// 只处理「头部已完整读到、同主机、改写后不引入请求体」的场景：连接已按原主机建立，跨主机改写会让请求发到错误上游；
/// 请求正文按流式转发，改写正文需要缓冲全部正文，当前不支持（跳过并记日志，保留原请求继续转发 = fail-open）。
/// </para>
/// </summary>
internal static class ProxyRewriteBridge
{
    private const int MaxHeaderBytes = 16 * 1024;

    /// <summary>尝试按规则改写请求头；无命中/不可改写返回 <c>null</c>（调用方原样转发）。</summary>
    /// <param name="engine">重写引擎。</param>
    /// <param name="head">请求头字节（含结尾空行）。</param>
    /// <param name="tail">请求头之后已读到的正文前缀（原样保留）。</param>
    /// <param name="warn">跳过原因回调（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    internal static async ValueTask<byte[]?> TryRewriteAsync(
        IRewriteEngine engine,
        ReadOnlyMemory<byte> head,
        ReadOnlyMemory<byte> tail,
        Action<string>? warn,
        CancellationToken ct)
    {
        var request = TryParse(head);
        if (request is null)
        {
            return null;
        }

        var outcome = await engine.ApplyRequestAsync(new HttpExchangeContext(null, null, null, request), ct).ConfigureAwait(false);
        if (!outcome.IsModified || outcome.Request is not { } rewritten)
        {
            return null;
        }

        if (!string.Equals(rewritten.Host, request.Host, StringComparison.OrdinalIgnoreCase))
        {
            warn?.Invoke($"跨主机改写未支持（连接已按 {request.Host} 建立），已跳过：{rewritten.Host}");
            return null;
        }

        if (rewritten.Body.RawLength > 0)
        {
            warn?.Invoke("请求体重写未支持（正文按流式转发），已跳过。");
            return null;
        }

        var head2 = Serialize(rewritten);
        if (head2.Length > MaxHeaderBytes)
        {
            warn?.Invoke($"改写后请求头超过 {MaxHeaderBytes} 字节上限，已跳过。");
            return null;
        }

        var result = new byte[head2.Length + tail.Length];
        head2.CopyTo(result, 0);
        tail.CopyTo(result.AsMemory(head2.Length));
        return result;
    }

    /// <summary>
    /// 解析请求头（含结尾空行）为请求模型；无法解析返回 <c>null</c>。
    /// 解密后的请求行是 origin-form（<c>/path</c>），此时用 <paramref name="fallbackHost"/> / <paramref name="fallbackScheme"/>
    /// （来自 CONNECT 目标）补全主机与协议，只用于规则评估与观测，不改转发字节。
    /// </summary>
    /// <param name="head">请求头字节（含结尾空行）。</param>
    /// <param name="fallbackHost">origin-form 时补全的主机（可空）。</param>
    /// <param name="fallbackScheme">origin-form 时补全的协议（默认 https）。</param>
    internal static HttpRequestData? ParseRequest(ReadOnlyMemory<byte> head, string? fallbackHost = null, string? fallbackScheme = null) =>
        TryParse(head, fallbackHost, fallbackScheme);

    /// <summary>
    /// 把断点放行时提交的修改应用到请求头，返回「新请求头 + 已读正文前缀」。
    /// 与转发侧改写同样的边界：只支持同主机、不改正文（正文流式转发），超出即忽略对应字段并告警；
    /// 无有效修改或超过头上限返回 <c>null</c>（调用方用原请求继续转发）。
    /// </summary>
    /// <param name="request">已解析的请求（含主机与协议）。</param>
    /// <param name="tail">已读到的正文前缀（原样保留）。</param>
    /// <param name="edit">断点修改。</param>
    /// <param name="warn">忽略原因回调（可空）。</param>
    internal static byte[]? ApplyBreakpointEdit(
        HttpRequestData request,
        ReadOnlyMemory<byte> tail,
        BreakpointEdit edit,
        Action<string>? warn)
    {
        var method = string.IsNullOrWhiteSpace(edit.Method) ? request.Method : edit.Method.Trim();
        var path = request.Path;
        var query = request.QueryString;
        if (!string.IsNullOrWhiteSpace(edit.Url))
        {
            if (!Uri.TryCreate(edit.Url.Trim(), UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                warn?.Invoke($"断点修改的 URL 不是 http/https 绝对地址，已忽略：{edit.Url}");
            }
            else if (!SameAuthority(uri, request.Host))
            {
                warn?.Invoke($"断点改主机未支持（连接已按 {request.Host} 建立），已忽略 URL 修改：{uri.Authority}");
            }
            else
            {
                path = uri.AbsolutePath.Length == 0 ? "/" : uri.AbsolutePath;
                query = uri.Query;
            }
        }

        var headers = request.Headers;
        if (!string.IsNullOrWhiteSpace(edit.Headers))
        {
            var parsed = new HttpHeaders();
            foreach (var line in edit.Headers.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
            {
                var colon = line.IndexOf(':', StringComparison.Ordinal);
                if (colon <= 0)
                {
                    continue;
                }

                parsed.Add(line[..colon].Trim(), line[(colon + 1)..].Trim());
            }

            if (parsed.Count > 0)
            {
                headers = parsed;
            }
            else
            {
                warn?.Invoke("断点修改的头文本无法解析（每行 Name: Value），已忽略。");
            }
        }

        if (!string.IsNullOrWhiteSpace(edit.Body))
        {
            warn?.Invoke("断点改正文未支持（正文按流式转发），已忽略正文修改。");
        }

        // 无有效改动直接返回 null：不把绝对 URL 形式的请求行改成 origin-form（没必要动上游可接受的字节）。
        if (string.Equals(method, request.Method, StringComparison.Ordinal)
            && string.Equals(path, request.Path, StringComparison.Ordinal)
            && string.Equals(query, request.QueryString, StringComparison.Ordinal)
            && ReferenceEquals(headers, request.Headers))
        {
            return null;
        }

        var updated = request with { Method = method, Path = path, QueryString = query, Headers = headers };
        var head2 = Serialize(updated);
        if (head2.Length > MaxHeaderBytes)
        {
            warn?.Invoke($"断点修改后的请求头超过 {MaxHeaderBytes} 字节上限，已忽略。");
            return null;
        }

        var result = new byte[head2.Length + tail.Length];
        head2.CopyTo(result, 0);
        tail.CopyTo(result.AsMemory(head2.Length));
        return result;
    }

    /// <summary>
    /// WebHook 外部决策（F74）：WebHook 运行中且持有接管权时，把请求摘要发给外部决策端点，读回 <c>{"decision":"allow|deny"}</c>。
    /// 未接管 / 请求头无法解析 / 决策为 Fallback（超时、非 2xx、无法识别）一律返回 <see cref="WebHookGateVerdict.PassThrough"/>，
    /// 由调用方回落到内置规则（fail-open）。外发载荷只含方法、URL、主机、路径与查询串，不含请求头与正文，
    /// 避免把 Cookie / Authorization 等敏感头外发。
    /// </summary>
    /// <param name="dispatcher">WebHook 分发器。</param>
    /// <param name="gate">自动化互斥门（判断请求域是否由 WebHook 接管）。</param>
    /// <param name="requestHead">请求头字节（含结尾空行）。</param>
    /// <param name="warn">跳过 / 异常原因回调（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    internal static async ValueTask<WebHookGateVerdict> TryDecideWebHookAsync(
        IWebHookDispatcher dispatcher,
        IAutomationGate gate,
        ReadOnlyMemory<byte> requestHead,
        Action<string>? warn,
        CancellationToken ct)
    {
        // 只有 WebHook 持有接管权且运行中才参与决策；否则请求域仍归内置规则所有。
        if (gate.Owner != AutomationDomain.WebHook || !dispatcher.IsRunning)
        {
            return WebHookGateVerdict.PassThrough;
        }

        var request = TryParse(requestHead);
        if (request is null)
        {
            warn?.Invoke("WebHook 外部决策跳过：请求头无法解析，回落内置规则。");
            return WebHookGateVerdict.PassThrough;
        }

        // 最小摘要载荷：不携带任何请求头与正文，外部只按方法 / URL / 主机 / 路径 / 查询串决策。
        var payload = JsonSerializer.Serialize(new
        {
            @event = "netlens.webhook.decision",
            method = request.Method,
            url = request.Url.ToString(),
            host = request.Host,
            path = request.Path,
            query = request.QueryString,
        });

        AutomationDecision decision;
        try
        {
            decision = await dispatcher.DecideAsync(payload, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 外部决策不应拖垮转发链路：任何异常都回落内置规则。
            warn?.Invoke($"WebHook 外部决策异常（{ex.GetType().Name}），回落内置规则。");
            return WebHookGateVerdict.PassThrough;
        }

        return decision.Kind switch
        {
            AutomationDecisionKind.Allow => WebHookGateVerdict.Allowed,
            AutomationDecisionKind.Deny => WebHookGateVerdict.Denied,
            _ => WebHookGateVerdict.PassThrough,
        };
    }

    /// <summary>
    /// 规则直接回包（F256 / F251）：命中时把合成响应写给客户端并返回 <c>true</c>；
    /// 请求无法解析、未命中或规则执行异常返回 <c>false</c>，由调用方照旧转发（fail-open）。
    /// </summary>
    /// <param name="blocker">直接回包器。</param>
    /// <param name="requestHead">请求字节（含头）。</param>
    /// <param name="client">客户端流。</param>
    /// <param name="warn">跳过原因回调（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    internal static async ValueTask<bool> TryServeMockResponseAsync(
        IRequestBlocker blocker,
        ReadOnlyMemory<byte> requestHead,
        Stream client,
        Action<string>? warn,
        CancellationToken ct)
    {
        var request = TryParse(requestHead);
        if (request is null)
        {
            return false;
        }

        HttpResponseData? response;
        try
        {
            response = await blocker.EvaluateAsync(new HttpExchangeContext(null, null, null, request, null), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            warn?.Invoke($"规则执行失败（{ex.GetType().Name}），已照旧转发。");
            return false;
        }

        if (response is null)
        {
            return false;
        }

        await client.WriteAsync(Serialize(response), ct).ConfigureAwait(false);
        if (response.Body.RawLength > 0)
        {
            await client.WriteAsync(response.Body.Raw, ct).ConfigureAwait(false);
        }

        await client.FlushAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// 读上游响应头并按响应阶段规则改写，返回「应写给客户端的字节」（改写后的头 + 已读到的正文前缀）。
    /// 读不到数据返回空数组；头不完整、解析失败或改写条件不满足时返回已读字节原样转发（fail-open）。
    /// </summary>
    /// <param name="engine">重写引擎。</param>
    /// <param name="requestBytes">已发出的请求字节（含头，可能已改写）。</param>
    /// <param name="upstream">上游流。</param>
    /// <param name="idleTimeout">读响应头的等待上限。</param>
    /// <param name="warn">跳过原因回调（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    internal static async ValueTask<byte[]> ReadAndRewriteResponseAsync(
        IRewriteEngine engine,
        ReadOnlyMemory<byte> requestBytes,
        Stream upstream,
        TimeSpan idleTimeout,
        Action<string>? warn,
        CancellationToken ct)
    {
        var (head, body) = await ReadHeadAsync(upstream, idleTimeout, warn, ct).ConfigureAwait(false);
        if (head.Length == 0)
        {
            return [];
        }

        var request = TryParse(requestBytes);
        var response = TryParseResponse(head);
        if (request is null || response is null)
        {
            return Concat(head, body);
        }

        RewriteOutcome outcome;
        try
        {
            outcome = await engine.ApplyResponseAsync(new HttpExchangeContext(null, null, null, request, response), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            warn?.Invoke($"响应阶段规则执行失败（{ex.GetType().Name}），已原样转发。");
            return Concat(head, body);
        }

        if (!outcome.IsModified || outcome.Response is not { } rewritten)
        {
            return Concat(head, body);
        }

        // 正文按流式转发：改正文或改正文长度都会让下游收到不一致的响应，直接跳过。
        if (rewritten.Body.RawLength > 0)
        {
            warn?.Invoke("响应正文重写未支持（正文按流式转发），已跳过。");
            return Concat(head, body);
        }

        if (!SameHeader(rewritten, response, "Content-Length") || !SameHeader(rewritten, response, "Transfer-Encoding"))
        {
            warn?.Invoke("响应正文长度/分块方式被修改（正文未改），已跳过以免下游解析错乱。");
            return Concat(head, body);
        }

        var head2 = Serialize(rewritten);
        if (head2.Length > MaxHeaderBytes)
        {
            warn?.Invoke($"改写后响应头超过 {MaxHeaderBytes} 字节上限，已跳过。");
            return Concat(head, body);
        }

        return Concat(head2, body);
    }

    private static bool SameHeader(HttpResponseData left, HttpResponseData right, string name) =>
        string.Equals(left.Headers.Get(name), right.Headers.Get(name), StringComparison.OrdinalIgnoreCase);

    /// <summary>读到响应头结束（含空行）为止；超上限或超时返回已读字节与无正文前缀。</summary>
    private static async ValueTask<(byte[] Head, byte[] Body)> ReadHeadAsync(
        Stream upstream,
        TimeSpan idleTimeout,
        Action<string>? warn,
        CancellationToken ct)
    {
        var buffer = new byte[MaxHeaderBytes];
        var read = 0;
        while (read < buffer.Length)
        {
            int count;
            using (var idle = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                idle.CancelAfter(idleTimeout);
                try
                {
                    count = await upstream.ReadAsync(buffer.AsMemory(read), idle.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    break;
                }
            }

            if (count == 0)
            {
                break;
            }

            read += count;
            var end = IndexOfHeaderEnd(buffer.AsSpan(0, read));
            if (end >= 0)
            {
                return (buffer[..end], buffer[end..read]);
            }
        }

        if (read == buffer.Length)
        {
            warn?.Invoke($"响应头超过 {MaxHeaderBytes} 字节上限，已原样转发。");
        }

        return (buffer[..read], []);
    }

    /// <summary>返回头结束位置（含结尾 <c>\r\n\r\n</c> 的下一字节），未结束返回 -1。</summary>
    private static int IndexOfHeaderEnd(ReadOnlySpan<byte> buffer)
    {
        for (var i = 3; i < buffer.Length; i++)
        {
            if (buffer[i] == (byte)'\n' && buffer[i - 1] == (byte)'\r' && buffer[i - 2] == (byte)'\n' && buffer[i - 3] == (byte)'\r')
            {
                return i + 1;
            }
        }

        return -1;
    }

    private static HttpResponseData? TryParseResponse(ReadOnlyMemory<byte> head)
    {
        var text = Encoding.UTF8.GetString(head.Span);
        var end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (end < 0)
        {
            return null;
        }

        var lines = text[..end].Split("\r\n");
        var parts = lines[0].Split(' ', 3);
        if (parts.Length < 2
            || !parts[0].StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var status))
        {
            return null;
        }

        var headers = new HttpHeaders();
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            headers.Add(line[..colon].Trim(), line[(colon + 1)..].Trim());
        }

        return new HttpResponseData(
            status,
            parts.Length > 2 ? parts[2] : string.Empty,
            parts[0],
            headers,
            BodyPayload.Empty,
            DateTimeOffset.UtcNow,
            IsComplete: false);
    }

    private static byte[] Serialize(HttpResponseData response)
    {
        var builder = new StringBuilder(512);
        builder.Append(response.HttpVersion).Append(' ').Append(response.StatusCode);
        if (!string.IsNullOrEmpty(response.ReasonPhrase))
        {
            builder.Append(' ').Append(response.ReasonPhrase);
        }

        builder.Append("\r\n");
        foreach (var header in response.Headers)
        {
            builder.Append(header.Key).Append(": ").Append(header.Value).Append("\r\n");
        }

        builder.Append("\r\n");
        return Encoding.UTF8.GetBytes(builder.ToString());
    }

    private static byte[] Concat(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
    {
        var result = new byte[first.Length + second.Length];
        first.CopyTo(result);
        second.CopyTo(result.AsSpan(first.Length));
        return result;
    }

    private static HttpRequestData? TryParse(ReadOnlyMemory<byte> head, string? fallbackHost = null, string? fallbackScheme = null)
    {
        var text = Encoding.UTF8.GetString(head.Span);
        var end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (end < 0)
        {
            return null;
        }

        var lines = text[..end].Split("\r\n");
        var parts = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3)
        {
            return null;
        }

        string scheme;
        string host;
        string path;
        string query;
        if (Uri.TryCreate(parts[1], UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            scheme = uri.Scheme;
            host = uri.Authority;
            path = uri.AbsolutePath;
            query = uri.Query;
        }
        else if (fallbackHost is not null && parts[1].StartsWith('/'))
        {
            // 解密后的 origin-form：主机与协议由 CONNECT 目标给出。
            scheme = fallbackScheme ?? Uri.UriSchemeHttps;
            host = fallbackHost;
            var split = parts[1].IndexOf('?', StringComparison.Ordinal);
            path = split < 0 ? parts[1] : parts[1][..split];
            query = split < 0 ? string.Empty : parts[1][split..];
        }
        else
        {
            return null;
        }

        var headers = new HttpHeaders();
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            headers.Add(line[..colon].Trim(), line[(colon + 1)..].Trim());
        }

        return new HttpRequestData(
            parts[0],
            scheme,
            host,
            path.Length == 0 ? "/" : path,
            query,
            parts[2],
            headers,
            BodyPayload.Empty,
            DateTimeOffset.UtcNow);
    }

    /// <summary>编辑 URL 的主机是否与已建立连接的主机一致（允许省略默认端口：https 443 / http 80）。</summary>
    private static bool SameAuthority(Uri uri, string requestHost)
    {
        var colon = requestHost.LastIndexOf(':');
        var host = colon > 0 ? requestHost[..colon] : requestHost;
        var port = colon > 0 && int.TryParse(requestHost[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;
        if (!string.Equals(uri.Host, host, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (port == 0)
        {
            return true;
        }

        var defaultPort = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ? 443 : 80;
        return uri.IsDefaultPort ? port == defaultPort : uri.Port == port;
    }

    private static byte[] Serialize(HttpRequestData request)
    {
        // QueryString 可能带或不带前导 '?'（内核模型允许两种写法），序列化时统一补齐。
        var query = string.IsNullOrEmpty(request.QueryString)
            ? string.Empty
            : request.QueryString.StartsWith('?') ? request.QueryString : "?" + request.QueryString;
        var builder = new StringBuilder(512);
        builder.Append(request.Method).Append(' ').Append(request.Path).Append(query).Append(' ').Append(request.HttpVersion).Append("\r\n");
        foreach (var header in request.Headers)
        {
            builder.Append(header.Key).Append(": ").Append(header.Value).Append("\r\n");
        }

        builder.Append("\r\n");
        return Encoding.UTF8.GetBytes(builder.ToString());
    }
}
