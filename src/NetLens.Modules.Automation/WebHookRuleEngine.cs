namespace NetLens.Modules.Automation;

using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;

/// <summary>
/// WebHook 规则匹配引擎（M21 / F268）：把规则表的匹配条件（与 Filtering 同源语法的**子集**）作用到交换摘要上，
/// 只有命中启用规则的交换才触发回调——替代原先「WebHook 接管后整批全量外发」的粗粒度语义。
/// </summary>
/// <remarks>
/// 支持语法（其余写法按无法解析处理：该规则跳过并记 <c>HOK-2004</c>，不影响其他规则与采集主链路）：
/// <list type="bullet">
/// <item>协议名裸词：<c>http</c> / <c>http2</c> / <c>websocket</c> / <c>sse</c> / <c>dns</c> / <c>tcp</c> / <c>udp</c>（按交换协议前缀或 URL 方案匹配）；</item>
/// <item>字段比较：<c>http.request.method</c> / <c>http.request.uri</c> / <c>http.request.url</c> / <c>http.host</c> / <c>http.response.code</c>，
/// 运算 <c>== != &gt; &gt;= &lt; &lt;= contains</c>（引号可省，数值比较自动按数字）；</item>
/// <item>组合：<c>&amp;&amp;</c>（与）与 <c>||</c>（或），从左到右求值，不支持括号与括号内取反。</item>
/// </list>
/// 没有任何启用规则时不过滤（沿用全量回调，避免用户清空规则后完全收不到事件）。
/// </remarks>
public sealed class WebHookRuleEngine
{
    private const string Category = "Automation.WebHookRules";

    // 单条术语：字段名 + 运算符 + 值；或协议名裸词。值可选引号。
    private static readonly Regex TermPattern = new(
        @"^\s*(?<field>[A-Za-z][\w.]*)\s*(?<op>==|!=|>=|<=|>|<|\bcontains\b)\s*(?<value>.+?)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ProtocolPattern = new(
        @"^\s*(?<name>[A-Za-z][\w./]*)\s*$",
        RegexOptions.CultureInvariant);

    private readonly IAutomationRuleStore _store;
    private readonly ModuleLogContext _log;
    private readonly ConcurrentDictionary<string, RuleMatch?> _cache = new(StringComparer.Ordinal);
    private int _invalid;

    /// <summary>构造规则匹配引擎。</summary>
    /// <param name="store">自动化规则存储（每次求值取启用规则快照，支持面板实时改动）。</param>
    /// <param name="log">日志落点（可空；无法解析的条件记 <c>HOK-2004</c>）。</param>
    public WebHookRuleEngine(IAutomationRuleStore store, ILogSink? log = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _log = new ModuleLogContext(log ?? NullLogSink.Instance, "M21", Category);
    }

    /// <summary>无法解析而被跳过的规则条件条数（去重计数，fail-open）。</summary>
    public int InvalidRules => Volatile.Read(ref _invalid);

    /// <summary>单条交换是否命中任一启用规则。</summary>
    /// <param name="exchange">交换摘要。</param>
    /// <param name="domain">规则所属接管域（缺省 WebHook）。</param>
    public bool IsMatch(Exchange exchange, AutomationDomain domain = AutomationDomain.WebHook)
    {
        ArgumentNullException.ThrowIfNull(exchange);
        foreach (var matcher in Compile(domain))
        {
            if (matcher.IsMatch(exchange))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 过滤交换列表：只保留命中任一启用规则的条目。
    /// 该域没有启用规则（或规则全部无法解析）时原样返回，保持「未配置即全量回调」的既有行为。
    /// </summary>
    /// <param name="exchanges">待回调的交换摘要。</param>
    /// <param name="domain">规则所属接管域（缺省 WebHook）。</param>
    public IReadOnlyList<Exchange> Filter(IReadOnlyList<Exchange> exchanges, AutomationDomain domain = AutomationDomain.WebHook)
    {
        ArgumentNullException.ThrowIfNull(exchanges);
        if (exchanges.Count == 0)
        {
            return exchanges;
        }

        var matchers = Compile(domain);
        if (matchers.Count == 0)
        {
            return exchanges;
        }

        var matched = new List<Exchange>();
        foreach (var exchange in exchanges)
        {
            foreach (var matcher in matchers)
            {
                if (matcher.IsMatch(exchange))
                {
                    matched.Add(exchange);
                    break;
                }
            }
        }

        return matched;
    }

    // 取启用规则并编译（结果按条件文本缓存；解析失败的规则跳过并记一次 HOK-2004）。
    private List<RuleMatch> Compile(AutomationDomain domain)
    {
        var matchers = new List<RuleMatch>();
        foreach (var rule in _store.Snapshot(domain))
        {
            if (!rule.Enabled)
            {
                continue;
            }

            var matcher = _cache.GetOrAdd(rule.Match, Build);
            if (matcher is null)
            {
                continue;
            }

            matchers.Add(matcher);
        }

        return matchers;
    }

    private RuleMatch? Build(string expression)
    {
        var alternatives = new List<List<Term>>();
        foreach (var orPart in (expression ?? string.Empty).Split("||", StringSplitOptions.TrimEntries))
        {
            var terms = new List<Term>();
            foreach (var andPart in orPart.Split("&&", StringSplitOptions.TrimEntries))
            {
                if (ParseTerm(andPart) is not { } term)
                {
                    Interlocked.Increment(ref _invalid);
                    _log.Warn(LogEvents.WebHookRuleInvalid, "WebHook 规则条件无法解析，已跳过该规则：{0}", expression);
                    return null;
                }

                terms.Add(term);
            }

            if (terms.Count > 0)
            {
                alternatives.Add(terms);
            }
        }

        return alternatives.Count == 0 ? null : new RuleMatch(alternatives);
    }

    private static Term? ParseTerm(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (ProtocolPattern.Match(text) is { Success: true } protocol)
        {
            var name = protocol.Groups["name"].Value;
            return IsFieldName(name) ? null : Term.ForProtocol(name);
        }

        if (TermPattern.Match(text) is not { Success: true } match)
        {
            return null;
        }

        var field = match.Groups["field"].Value;
        var op = match.Groups["op"].Value.ToLowerInvariant() switch
        {
            "==" => TermOperator.Eq,
            "!=" => TermOperator.Ne,
            ">" => TermOperator.Gt,
            ">=" => TermOperator.Ge,
            "<" => TermOperator.Lt,
            "<=" => TermOperator.Le,
            _ => TermOperator.Contains,
        };
        var value = match.Groups["value"].Value.Trim().Trim('"').Trim('\'');
        return IsKnownField(field) ? Term.ForField(field, op, value) : null;
    }

    // 裸词为字段名（如只写 http.host）时视为无法解析，避免把字段名误当协议名。
    private static bool IsFieldName(string token) => token.Contains('.', StringComparison.Ordinal);

    // 规则只支持这些交换级字段（其余写法按无法解析处理并记 HOK-2004，不静默当成恒不命中）。
    private static bool IsKnownField(string field) => field.ToLowerInvariant() switch
    {
        "http.request.method" or "http.request.uri" or "http.request.url" or "http.host" or "http.response.code" => true,
        _ => false,
    };

    private sealed class RuleMatch
    {
        private readonly List<List<Term>> _alternatives;

        public RuleMatch(List<List<Term>> alternatives) => _alternatives = alternatives;

        public bool IsMatch(Exchange exchange)
        {
            foreach (var terms in _alternatives)
            {
                var all = true;
                foreach (var term in terms)
                {
                    if (!term.IsMatch(exchange))
                    {
                        all = false;
                        break;
                    }
                }

                if (all)
                {
                    return true;
                }
            }

            return false;
        }
    }

    private enum TermOperator
    {
        Eq,
        Ne,
        Gt,
        Ge,
        Lt,
        Le,
        Contains,
    }

    private sealed class Term
    {
        private readonly string? _protocol;
        private readonly string? _field;
        private readonly TermOperator _op;
        private readonly string _value;
        private readonly double? _number;

        private Term(string? protocol, string? field, TermOperator op, string value)
        {
            _protocol = protocol;
            _field = field;
            _op = op;
            _value = value;
            _number = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;
        }

        public static Term ForProtocol(string name) => new(name, null, TermOperator.Eq, string.Empty);

        public static Term ForField(string field, TermOperator op, string value) => new(null, field, op, value);

        public bool IsMatch(Exchange exchange)
        {
            if (_protocol is { Length: > 0 } protocol)
            {
                return MatchesProtocol(protocol, exchange);
            }

            if (!TryReadField(exchange, out var actual))
            {
                return false;
            }

            if (_op == TermOperator.Contains)
            {
                return actual.Contains(_value, StringComparison.OrdinalIgnoreCase);
            }

            // 两侧都能解析为数字时按数值比较（如 http.response.code >= 500），否则按文本不区分大小写比较。
            int compare;
            if (_number is { } number && double.TryParse(actual, NumberStyles.Float, CultureInfo.InvariantCulture, out var left))
            {
                compare = left.CompareTo(number);
            }
            else
            {
                compare = string.Compare(actual, _value, StringComparison.OrdinalIgnoreCase);
            }
            return _op switch
            {
                TermOperator.Eq => compare == 0,
                TermOperator.Ne => compare != 0,
                TermOperator.Gt => compare > 0,
                TermOperator.Ge => compare >= 0,
                TermOperator.Lt => compare < 0,
                TermOperator.Le => compare <= 0,
                _ => false,
            };
        }

        // 字段已知但该交换没有这个值（如无响应时的状态码）按不匹配处理。
        private bool TryReadField(Exchange exchange, out string actual)
        {
            switch (_field?.ToLowerInvariant())
            {
                case "http.request.method":
                    actual = exchange.Request.Method;
                    return true;
                case "http.request.uri":
                    actual = exchange.Request.Url.PathAndQuery;
                    return true;
                case "http.request.url":
                    actual = exchange.Request.Url.ToString();
                    return true;
                case "http.host":
                    actual = exchange.Request.Host;
                    return true;
                case "http.response.code":
                    actual = exchange.Response?.StatusCode.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                    return exchange.Response is not null;
                default:
                    actual = string.Empty;
                    return false;
            }
        }

        private static bool MatchesProtocol(string name, Exchange exchange) =>
            (exchange.Protocol ?? string.Empty).StartsWith(name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(exchange.Request.Scheme, name, StringComparison.OrdinalIgnoreCase);
    }
}
