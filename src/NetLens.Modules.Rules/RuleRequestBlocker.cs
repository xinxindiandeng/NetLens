namespace NetLens.Modules.Rules;

using System.Globalization;
using System.Text;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 规则直接回包（F256 回复器 / F251 拦截的动作落地）：
/// 按 <see cref="IRuleStore"/> 快照顺序找第一条「启用 + 应用平面 + 请求阶段 + 条件命中 + 含 <c>mock-response</c> 动作」的规则，
/// 合成响应直接回给客户端，不转发上游。未命中返回 <c>null</c>，由调用方照旧转发（fail-open）。
/// </summary>
public sealed class RuleRequestBlocker : IRequestBlocker
{
    /// <summary>直接回包动作类型。</summary>
    public const string MockResponseType = "mock-response";

    private const string DefaultContentType = "text/plain; charset=utf-8";

    private readonly IRuleStore? _store;
    private readonly IClock _clock;

    /// <summary>构造直接回包器。</summary>
    /// <param name="store">规则存储（可空；为空时恒返回 <c>null</c>）。</param>
    /// <param name="clock">时钟（可选）。</param>
    public RuleRequestBlocker(IRuleStore? store = null, IClock? clock = null)
    {
        _store = store;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <inheritdoc />
    public ValueTask<HttpResponseData?> EvaluateAsync(HttpExchangeContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ct.ThrowIfCancellationRequested();
        foreach (var rule in _store?.Snapshot() ?? [])
        {
            if (!rule.Enabled
                || rule.Scope != RuleScope.AppPlane
                || rule.Phase is not (RulePhase.Request or RulePhase.Both))
            {
                continue;
            }

            var action = rule.Actions.FirstOrDefault(
                action => action.Enabled && string.Equals(action.Type, MockResponseType, StringComparison.OrdinalIgnoreCase));
            if (action is null || !RuleConditionMatcher.Matches(rule.Condition, context))
            {
                continue;
            }

            return ValueTask.FromResult<HttpResponseData?>(Build(action, _clock.UtcNow));
        }

        return ValueTask.FromResult<HttpResponseData?>(null);
    }

    private static HttpResponseData Build(ActionDescriptor action, DateTimeOffset now)
    {
        var parameters = action.Parameters.ValueKind == JsonValueKind.Object ? action.Parameters : default;
        var status = ReadInt(parameters, "statusCode") ?? 200;
        var reason = ReadString(parameters, "reasonPhrase") is { Length: > 0 } custom ? custom : "OK";
        var body = Encoding.UTF8.GetBytes(ReadString(parameters, "body") ?? string.Empty);
        var contentType = ReadString(parameters, "contentType") is { Length: > 0 } type ? type : DefaultContentType;

        var headers = new HttpHeaders();
        headers.Set("Content-Type", contentType);
        headers.Set("Content-Length", body.Length.ToString(CultureInfo.InvariantCulture));
        headers.Set("Connection", "close");
        if (parameters.ValueKind == JsonValueKind.Object
            && parameters.TryGetProperty("headers", out var extra)
            && extra.ValueKind == JsonValueKind.Object)
        {
            foreach (var header in extra.EnumerateObject())
            {
                headers.Set(header.Name, header.Value.ValueKind == JsonValueKind.String ? header.Value.GetString() ?? string.Empty : header.Value.ToString());
            }
        }

        return new HttpResponseData(status, reason, "HTTP/1.1", headers, new BodyPayload(body, contentType), now, IsComplete: true);
    }

    private static string? ReadString(JsonElement parameters, string name) =>
        parameters.ValueKind == JsonValueKind.Object
        && parameters.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? ReadInt(JsonElement parameters, string name) =>
        parameters.ValueKind == JsonValueKind.Object
        && parameters.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out var parsed)
            ? parsed
            : null;
}
