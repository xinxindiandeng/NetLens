namespace NetLens.UI;

using System.Globalization;
using NetLens.Kernel.Models;

/// <summary>
/// 应用 / Web 工作台列表筛选表达式（纯函数）：按 <c>&amp;&amp;</c> 组合的条件逐项匹配 <see cref="TxnRow"/>。
/// 支持 <c>method</c> / <c>host</c> / <c>path</c> / <c>status</c> / <c>pid</c> / <c>len</c> / <c>proto</c> /
/// <c>process</c> / <c>app</c> / <c>app.name</c> / <c>app.pid</c> / <c>app.path</c> / <c>owner</c> 比较（<c>==</c> / <c>!=</c> / <c>contains</c> / <c>&lt; &lt;= &gt; &gt;=</c>）
/// 与协议 / 加密关键字（<c>http</c> / <c>https</c> / <c>http1</c> / <c>http2</c> / <c>ws</c> / <c>tunnel</c> /
/// <c>tls</c> / <c>tcp</c> / <c>udp</c> / <c>dns</c> 等）；无法识别时 <see cref="TryCompile"/> 返回 <c>false</c>，
/// 工作台退回显示过滤器语法（<c>tcp.port == 443</c> 等包级字段）。
/// </summary>
internal sealed class TxnFilter
{
    private static readonly string[] Operators =
    [
        " contains ",
        "==",
        "!=",
        ">=",
        "<=",
        ">",
        "<",
    ];

    private readonly Term[] _terms;

    private TxnFilter(Term[] terms) => _terms = terms;

    /// <summary>空条件（匹配全部行）。</summary>
    public static TxnFilter Empty { get; } = new([]);

    /// <summary>是否不含任何条件（匹配全部行）。</summary>
    public bool IsEmpty => _terms.Length == 0;

    /// <summary>编译表达式；表达式不是应用 / Web 事务语法（如包级字段 <c>tcp.port</c> 或非法写法）时返回 <c>false</c>。</summary>
    /// <param name="expression">过滤表达式。</param>
    /// <param name="filter">编译结果（失败时为空条件）。</param>
    /// <returns>是否按事务语法编译成功。</returns>
    public static bool TryCompile(string? expression, out TxnFilter filter)
    {
        var text = expression?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            filter = Empty;
            return true;
        }

        var parts = text.Split("&&", StringSplitOptions.TrimEntries);
        var terms = new List<Term>(parts.Length);
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part.Length == 0 || !TryParseTerm(part, out var term))
            {
                filter = Empty;
                return false;
            }

            terms.Add(term);
        }

        filter = new TxnFilter([.. terms]);
        return true;
    }

    /// <summary>过滤行：返回匹配的行（无条件或空表时原样返回，不复制）。</summary>
    /// <param name="rows">待过滤的事务行。</param>
    /// <returns>匹配的行。</returns>
    public IReadOnlyList<TxnRow> Apply(IReadOnlyList<TxnRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (_terms.Length == 0 || rows.Count == 0)
        {
            return rows;
        }

        var result = new List<TxnRow>(rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            if (Matches(rows[i]))
            {
                result.Add(rows[i]);
            }
        }

        return result;
    }

    /// <summary>判断单行是否命中全部条件。</summary>
    /// <param name="row">事务行。</param>
    /// <returns>是否命中。</returns>
    public bool Matches(TxnRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        for (var i = 0; i < _terms.Length; i++)
        {
            if (!_terms[i].Matches(row))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryParseTerm(string part, out Term term)
    {
        term = null!;
        string? field = null;
        string? op = null;
        string? value = null;
        foreach (var candidate in Operators)
        {
            var index = part.IndexOf(candidate, StringComparison.Ordinal);
            if (index <= 0)
            {
                continue;
            }

            field = part[..index].Trim().ToLowerInvariant();
            op = candidate.Trim();
            value = Unquote(part[(index + candidate.Length)..].Trim());
            break;
        }

        if (field is null)
        {
            var token = Unquote(part.Trim()).ToLowerInvariant();
            if (token.Length == 0 || token.Contains(' ') || token.Contains('.') || token.Contains('(') || token.Contains(')'))
            {
                return false;
            }

            term = Term.Keyword(token);
            return true;
        }

        if (!IsKnownField(field) || value is null || value.Length == 0)
        {
            return false;
        }

        if (op == "contains")
        {
            term = Term.Contains(field, value);
            return true;
        }

        if (IsNumericField(field))
        {
            if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
            {
                return false;
            }

            term = Term.Numeric(field, op!, number);
            return true;
        }

        if (op is "==" or "!=")
        {
            term = Term.Compare(field, op == "==", value);
            return true;
        }

        return false;
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2 && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
        {
            return value[1..^1];
        }

        return value;
    }

    private static bool IsKnownField(string field) => field is
        "method" or "host" or "path" or "status" or "pid" or "len" or "length" or
        "process" or "proc" or "app" or "app.name" or "app.pid" or "app.path" or
        "proto" or "protocol" or "owner" or "crypto" or "code";

    private static bool IsNumericField(string field) => field is "pid" or "app.pid" or "len" or "length" or "code";

    private static bool MatchKeyword(TxnRow row, string token) => token switch
    {
        "http" => row.ProtoKey == "http",
        "https" => row.CryptoKey == "tunnel",
        "http1" or "http1.1" => string.Equals(row.ProtoLabel, "HTTP/1.1", StringComparison.OrdinalIgnoreCase),
        "http2" => string.Equals(row.ProtoLabel, "HTTP/2", StringComparison.OrdinalIgnoreCase),
        "http3" => string.Equals(row.ProtoLabel, "HTTP/3", StringComparison.OrdinalIgnoreCase),
        "ws" or "websocket" => string.Equals(row.ProtoLabel, "WebSocket", StringComparison.OrdinalIgnoreCase)
            || row.Packet.AppProtocol == ProtocolId.WebSocket,
        "tunnel" => row.CryptoKey == "tunnel",
        "clear" => row.CryptoKey == "clear",
        "tls" => row.ProtoKey == "tls",
        "quic" => row.ProtoKey == "quic",
        "dns" => row.ProtoKey == "dns",
        "ssh" => row.ProtoKey == "ssh",
        "udp" => row.ProtoKey == "udp" || FlowHasTransport(row, "udp"),
        "tcp" => row.ProtoKey == "tcp" || FlowHasTransport(row, "tcp"),
        "arp" => row.ProtoKey == "arp",
        "unknown" => row.ProtoKey == "unknown",
        _ => string.Equals(row.ProtoKey, token, StringComparison.OrdinalIgnoreCase)
            || string.Equals(row.ProtoLabel, token, StringComparison.OrdinalIgnoreCase),
    };

    private static bool FlowHasTransport(TxnRow row, string transport)
    {
        var flow = row.Packet.Flow;
        return flow is not null
            && flow.StartsWith(transport, StringComparison.OrdinalIgnoreCase)
            && flow.Length > transport.Length
            && flow[transport.Length] == ' ';
    }

    private static string? FieldText(TxnRow row, string field) => field switch
    {
        "method" => row.Method,
        "host" => row.Host,
        "path" => row.Path,
        "status" => row.StatusKey,
        "process" or "proc" or "app" or "app.name" => row.ProcessName,
        "app.path" => row.Packet.ProcessPath,
        "proto" or "protocol" => row.ProtoLabel,
        "owner" => row.OwnerKey,
        "crypto" => row.CryptoKey,
        _ => null,
    };

    private static long? FieldNumber(TxnRow row, string field) => field switch
    {
        "len" or "length" => row.Packet.CapturedLength,
        "pid" or "app.pid" => row.Packet.Pid,
        "code" => row.Packet.HttpStatus,
        _ => null,
    };

    private static string StatusKeyOf(string value) => value.ToLowerInvariant() switch
    {
        "blocked" or "已拦截" => "blocked",
        "modified" or "已修改" => "modified",
        "dropped" or "已丢弃" => "dropped",
        "pass" or "passed" or "allowed" or "放行" => "pass",
        _ => value.ToLowerInvariant(),
    };

    private static bool TextEquals(TxnRow row, string field, string value)
    {
        if (field == "status")
        {
            var key = StatusKeyOf(value);
            return string.Equals(row.StatusKey, key, StringComparison.OrdinalIgnoreCase)
                || string.Equals(row.StatusLabel, value, StringComparison.OrdinalIgnoreCase);
        }

        if (field is "proto" or "protocol")
        {
            return string.Equals(row.ProtoLabel, value, StringComparison.OrdinalIgnoreCase)
                || string.Equals(row.ProtoKey, value, StringComparison.OrdinalIgnoreCase);
        }

        var actual = FieldText(row, field);
        return string.Equals(actual, value, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class Term
    {
        private readonly TermKind _kind;
        private readonly string _field;
        private readonly string _value;
        private readonly bool _equal;
        private readonly long _number;

        private Term(TermKind kind, string field, string value, bool equal, long number)
        {
            _kind = kind;
            _field = field;
            _value = value;
            _equal = equal;
            _number = number;
        }

        public static Term Keyword(string token) => new(TermKind.Keyword, string.Empty, token, false, 0);

        public static Term Contains(string field, string value) => new(TermKind.Contains, field, value, false, 0);

        public static Term Compare(string field, bool equal, string value) => new(TermKind.Compare, field, value, equal, 0);

        public static Term Numeric(string field, string op, long number)
        {
            var term = new Term(TermKind.Numeric, field, op, false, number);
            return term;
        }

        public bool Matches(TxnRow row) => _kind switch
        {
            TermKind.Keyword => MatchKeyword(row, _value),
            TermKind.Contains => Contains(row),
            TermKind.Compare => _equal ? TextEquals(row, _field, _value) : !TextEquals(row, _field, _value),
            _ => NumericMatches(row),
        };

        private bool Contains(TxnRow row)
        {
            if (_field is "proto" or "protocol")
            {
                return row.ProtoLabel.Contains(_value, StringComparison.OrdinalIgnoreCase)
                    || row.ProtoKey.Contains(_value, StringComparison.OrdinalIgnoreCase);
            }

            var actual = FieldText(row, _field);
            return actual is not null && actual.Contains(_value, StringComparison.OrdinalIgnoreCase);
        }

        private bool NumericMatches(TxnRow row)
        {
            if (FieldNumber(row, _field) is not { } actual)
            {
                return false;
            }

            return _value switch
            {
                "==" => actual == _number,
                "!=" => actual != _number,
                ">" => actual > _number,
                ">=" => actual >= _number,
                "<" => actual < _number,
                "<=" => actual <= _number,
                _ => false,
            };
        }
    }

    private enum TermKind
    {
        Keyword,
        Contains,
        Compare,
        Numeric,
    }
}
