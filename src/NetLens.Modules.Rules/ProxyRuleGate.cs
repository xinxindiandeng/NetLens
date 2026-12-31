namespace NetLens.Modules.Rules;

using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 转发侧规则闸（F251 断点拦截 / F252 连接目标改写）：按 <see cref="IRuleStore"/> 快照匹配
/// <c>redirect</c>（协议 + 原地址 → 重定向至，连接目标改写）与 <c>breakpoint</c>（请求阶段 + 条件命中，暂停等待）。
/// <para>
/// 两类动作各取第一条命中的启用规则；参数缺失、地址非法或条件异常一律视为未命中（fail-open，由代理原样转发）。
/// 重定向只改 TCP 连接目标，不改请求字节（Host 头与 SNI 仍用原主机），因此仅支持同为明文 / 同为 TLS 的转发；
/// 跨协议（https → http）不在此处降级。
/// </para>
/// </summary>
public sealed class ProxyRuleGate : IProxyRuleGate
{
    /// <summary>断点动作类型（拦截器面板）。</summary>
    public const string BreakpointType = "breakpoint";

    /// <summary>重定向动作类型（重定向面板）。</summary>
    public const string RedirectType = "redirect";

    private readonly IRuleStore? _store;

    /// <summary>构造规则闸。</summary>
    /// <param name="store">规则存储（可空；为空时恒返回 <see cref="ProxyInterception.None"/>）。</param>
    public ProxyRuleGate(IRuleStore? store = null) => _store = store;

    /// <inheritdoc />
    public bool HasBreakpointRules => (_store?.Snapshot() ?? []).Any(
        rule => rule.Enabled
            && rule.Scope == RuleScope.AppPlane
            && rule.Phase is RulePhase.Request or RulePhase.Both
            && rule.Actions.Any(action => action.Enabled && string.Equals(action.Type, BreakpointType, StringComparison.OrdinalIgnoreCase)));

    /// <inheritdoc />
    public ValueTask<ProxyInterception> EvaluateAsync(HttpExchangeContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ct.ThrowIfCancellationRequested();
        var rules = _store?.Snapshot() ?? [];
        if (rules.Count == 0)
        {
            return ValueTask.FromResult(ProxyInterception.None);
        }

        var redirect = FindRedirect(rules, context.Request);
        var pause = FindBreakpoint(rules, context);
        if (redirect is null && pause is null)
        {
            return ValueTask.FromResult(ProxyInterception.None);
        }

        return ValueTask.FromResult(new ProxyInterception
        {
            RedirectHost = redirect?.Host,
            RedirectPort = redirect?.Port ?? 0,
            Pause = pause,
        });
    }

    /// <summary>找第一条命中的重定向规则（协议 + 原地址匹配，重定向至解析为 host:port）。</summary>
    private static (string Host, int Port)? FindRedirect(IReadOnlyList<RuleDefinition> rules, HttpRequestData request)
    {
        foreach (var rule in rules)
        {
            if (!rule.Enabled || rule.Scope != RuleScope.AppPlane)
            {
                continue;
            }

            foreach (var action in rule.Actions)
            {
                if (action.Enabled
                    && string.Equals(action.Type, RedirectType, StringComparison.OrdinalIgnoreCase)
                    && TryResolveRedirect(action, request, out var host, out var port))
                {
                    return (host, port);
                }
            }
        }

        return null;
    }

    private static bool TryResolveRedirect(ActionDescriptor action, HttpRequestData request, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        var parameters = action.Parameters;
        if (parameters.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var protocol = ReadString(parameters, "protocol");
        var from = ReadString(parameters, "from");
        var to = ReadString(parameters, "to");
        if (from.Length == 0 || to.Length == 0 || !ProtocolMatches(protocol, request.Scheme))
        {
            return false;
        }

        // 原地址复用规则条件的主机通配语义（支持 *.example.com:80 这种带端口的写法）。
        var context = new HttpExchangeContext(null, null, null, request);
        if (!RuleConditionMatcher.Matches(new RuleCondition { HostPattern = from }, context))
        {
            return false;
        }

        return TryParseTarget(to, request.Scheme, out host, out port);
    }

    private static bool ProtocolMatches(string protocol, string scheme) => protocol.ToUpperInvariant() switch
    {
        "HTTP" => string.Equals(scheme, "http", StringComparison.OrdinalIgnoreCase),
        "HTTPS" or "TLS" => string.Equals(scheme, "https", StringComparison.OrdinalIgnoreCase),
        _ => true,
    };

    /// <summary>解析重定向目标：<c>host:port</c> 与 <c>http(s)://host[:port][/path]</c> 均可，缺端口按原协议默认端口。</summary>
    private static bool TryParseTarget(string to, string scheme, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        var text = to.Trim();
        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
        {
            host = uri.Host;
            port = uri.Port > 0 ? uri.Port : DefaultPort(uri.Scheme);
            return true;
        }

        var colon = text.LastIndexOf(':');
        if (colon > 0
            && text.IndexOf(':') == colon
            && int.TryParse(text[(colon + 1)..], out var parsed)
            && parsed is > 0 and < 65536)
        {
            host = text[..colon];
            port = parsed;
            return host.Length > 0;
        }

        host = text;
        port = DefaultPort(scheme);
        return host.Length > 0 && port > 0;
    }

    private static int DefaultPort(string scheme) =>
        string.Equals(scheme, "https", StringComparison.OrdinalIgnoreCase) ? 443 : 80;

    /// <summary>找第一条命中的断点规则（启用 + 应用平面 + 请求阶段 + 条件命中 + 含 breakpoint 动作）。</summary>
    private static BreakpointRequest? FindBreakpoint(IReadOnlyList<RuleDefinition> rules, HttpExchangeContext context)
    {
        foreach (var rule in rules)
        {
            if (!rule.Enabled
                || rule.Scope != RuleScope.AppPlane
                || rule.Phase is not (RulePhase.Request or RulePhase.Both))
            {
                continue;
            }

            var hasAction = rule.Actions.Any(
                action => action.Enabled && string.Equals(action.Type, BreakpointType, StringComparison.OrdinalIgnoreCase));
            if (!hasAction || !RuleConditionMatcher.Matches(rule.Condition, context))
            {
                continue;
            }

            var request = context.Request;
            var summary = $"{request.Method} {request.Scheme}://{request.Host}{request.Path}";
            return new BreakpointRequest("Request", summary, RuleId: rule.Id == Guid.Empty ? null : rule.Id.ToString());
        }

        return null;
    }

    private static string ReadString(JsonElement parameters, string name) =>
        parameters.ValueKind == JsonValueKind.Object
        && parameters.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? (value.GetString() ?? string.Empty).Trim()
            : string.Empty;
}
