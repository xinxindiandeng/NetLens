namespace NetLens.Modules.Automation;

using System.Diagnostics;
using System.Net.Http;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>自动化分发共用的 URL 校验与 JSON POST 辅助（M21）。</summary>
internal static class AutomationHttp
{
    /// <summary>校验并返回 http / https 绝对 URL；非法抛 <c>automation.invalid_url</c>。</summary>
    /// <param name="url">输入地址。</param>
    /// <param name="label">字段名（用于中文错误）。</param>
    public static Uri NormalizeUrl(string? url, string label = "目标地址")
    {
        var trimmed = (url ?? string.Empty).Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "automation.invalid_url", $"{label}必须是 http 或 https 的绝对 URL。"));
        }

        return uri;
    }

    /// <summary>脱敏目标（仅协议 + 主机 + 端口，不含路径与查询串，避免把令牌写日志）。</summary>
    /// <param name="uri">目标地址。</param>
    public static string SafeTarget(Uri uri) => uri.GetLeftPart(UriPartial.Authority);

    /// <summary>POST JSON 并返回统一结果（超时 / 网络错误不抛异常）。</summary>
    /// <param name="httpClient">可注入客户端（空则每次创建临时客户端）。</param>
    /// <param name="uri">目标地址。</param>
    /// <param name="payloadJson">JSON 载荷。</param>
    /// <param name="timeout">超时。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task<AutomationDispatchResult> PostJsonAsync(
        HttpClient? httpClient,
        Uri uri,
        string payloadJson,
        TimeSpan timeout,
        CancellationToken ct) =>
        (await PostJsonForBodyAsync(httpClient, uri, payloadJson, timeout, ct).ConfigureAwait(false)).Result;

    /// <summary>POST JSON 并连同响应体返回（外部决策要读回 <c>{"decision":...}</c>；响应体截断 4 KB）。</summary>
    /// <param name="httpClient">可注入客户端（空则每次创建临时客户端）。</param>
    /// <param name="uri">目标地址。</param>
    /// <param name="payloadJson">JSON 载荷。</param>
    /// <param name="timeout">超时。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task<(AutomationDispatchResult Result, string? Body)> PostJsonForBodyAsync(
        HttpClient? httpClient,
        Uri uri,
        string payloadJson,
        TimeSpan timeout,
        CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        var owned = httpClient is null ? new HttpClient() : null;
        var client = httpClient ?? owned!;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, uri)
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json"),
            };
            using var response = await client.SendAsync(request, timeoutCts.Token).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            var body = response.IsSuccessStatusCode
                ? Truncate(await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false))
                : null;
            stopwatch.Stop();
            return response.IsSuccessStatusCode
                ? (new AutomationDispatchResult(true, code, $"HTTP {code}，耗时 {stopwatch.ElapsedMilliseconds} ms", stopwatch.ElapsedMilliseconds), body)
                : (new AutomationDispatchResult(false, code, $"目标返回 HTTP {code}", stopwatch.ElapsedMilliseconds), null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            stopwatch.Stop();
            return (new AutomationDispatchResult(false, 0, $"目标超时（{timeout.TotalSeconds:F0} 秒）", stopwatch.ElapsedMilliseconds), null);
        }
        catch (HttpRequestException ex)
        {
            stopwatch.Stop();
            return (new AutomationDispatchResult(false, 0, $"目标网络错误：{ex.Message}", stopwatch.ElapsedMilliseconds), null);
        }
        finally
        {
            owned?.Dispose();
        }
    }

    /// <summary>响应体截断到 4 KB，避免异常目标回大体积内容。</summary>
    private static string? Truncate(string? body) =>
        body is null ? null : body.Length <= 4096 ? body : body[..4096];
}
