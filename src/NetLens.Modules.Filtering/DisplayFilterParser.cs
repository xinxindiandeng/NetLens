namespace NetLens.Modules.Filtering;

/// <summary>显示过滤器语法分析器（递归下降，优先级：括号 &gt; 非 &gt; 与 &gt; 或）。</summary>
public sealed class DisplayFilterParser
{
    /// <summary>过滤表达式最大长度（防超长输入拖慢解析 / 占用内存）。</summary>
    internal const int MaxExpressionLength = 16 * 1024;

    /// <summary>过滤表达式最大嵌套层数（防递归下降解析器栈溢出）。</summary>
    internal const int MaxDepth = 64;

    private readonly FilterFieldRegistry? _fields;
    private int _depth;
    private DisplayFilterLexer _lexer;
    private FilterToken _current;
    private FilterToken? _peeked;

    /// <summary>构造解析器（字段注册表用于将来类型检查，当前仅保留引用）。</summary>
    public DisplayFilterParser(FilterFieldRegistry? fields = null)
    {
        _fields = fields;
        _lexer = new DisplayFilterLexer(string.Empty);
        _current = new FilterToken(FilterTokenKind.End, string.Empty, 0, 0);
    }

    /// <summary>解析表达式；失败抛 <see cref="FilterParseException"/>。</summary>
    public FilterExpression Parse(string input)
    {
        if (input is { Length: > MaxExpressionLength })
        {
            throw new FilterParseException(new FilterError(0, input.Length, $"过滤表达式过长（最多 {MaxExpressionLength} 个字符）。", Code: "filter.too_long"));
        }

        Reset(input);
        var expression = ParseOr();
        if (_current.Kind != FilterTokenKind.End)
        {
            throw Syntax($"多余的标记 '{_current.Text}'。");
        }

        return expression;
    }

    /// <summary>解析表达式；失败返回 <c>false</c> 与结构化错误。</summary>
    public bool TryParse(string input, out FilterExpression? expression, out FilterError? error)
    {
        try
        {
            expression = Parse(input);
            error = null;
            return true;
        }
        catch (FilterParseException ex)
        {
            expression = null;
            error = ex.Error;
            return false;
        }
    }

    private void Reset(string input)
    {
        _ = _fields;
        _depth = 0;
        _lexer = new DisplayFilterLexer(input ?? string.Empty);
        _peeked = null;
        _current = _lexer.Next();
    }

    private FilterExpression ParseOr()
    {
        EnterDepth();
        try
        {
            var left = ParseAnd();
            while (_current.Kind == FilterTokenKind.Or)
            {
                Advance();
                left = new OrExpr(left, ParseAnd());
            }

            return left;
        }
        finally
        {
            _depth--;
        }
    }

    private FilterExpression ParseAnd()
    {
        var left = ParseNot();
        while (_current.Kind == FilterTokenKind.And)
        {
            Advance();
            left = new AndExpr(left, ParseNot());
        }

        return left;
    }

    private FilterExpression ParseNot()
    {
        if (_current.Kind == FilterTokenKind.Not)
        {
            EnterDepth();
            try
            {
                Advance();
                return new NotExpr(ParseNot());
            }
            finally
            {
                _depth--;
            }
        }

        return ParsePrimary();
    }

    private void EnterDepth()
    {
        if (++_depth > MaxDepth)
        {
            _depth--;
            throw new FilterParseException(new FilterError(_current.Position, Math.Max(_current.Length, 1), $"过滤表达式嵌套过深（最多 {MaxDepth} 层）。", Code: "filter.too_deep"));
        }
    }

    private FilterExpression ParsePrimary()
    {
        if (_current.Kind == FilterTokenKind.LParen)
        {
            Advance();
            var inner = ParseOr();
            Expect(FilterTokenKind.RParen, "缺少右括号 ')'。");
            return inner;
        }

        if (_current.Kind != FilterTokenKind.Identifier)
        {
            throw Syntax($"期望字段名，但遇到 '{_current.Text}'。");
        }

        var field = _current.Text;
        Advance();
        if (_current.Kind == FilterTokenKind.In)
        {
            Advance();
            return ParseSet(field, SetOperator.In);
        }

        if (_current.Kind == FilterTokenKind.Not && Peek().Kind == FilterTokenKind.In)
        {
            Advance();
            Advance();
            return ParseSet(field, SetOperator.NotIn);
        }

        if (TryReadOperator(out var op))
        {
            return new CompareExpr(field, op, ParseValue());
        }

        if (_current.Kind is FilterTokenKind.And or FilterTokenKind.Or or FilterTokenKind.RParen or FilterTokenKind.End)
        {
            // 裸字段名等价于该布尔字段为 true（如 http、tcp.port 存在性检查）。
            return new CompareExpr(field, CompareOperator.Eq, new FilterValue(FilterValueKind.Boolean, "true", Boolean: true));
        }

        throw Syntax($"字段 '{field}' 后缺少运算符。");
    }

    private SetExpr ParseSet(string field, SetOperator op)
    {
        Expect(FilterTokenKind.LBrace, "in 之后需要 '{'。");
        if (_current.Kind == FilterTokenKind.RBrace)
        {
            throw Syntax("集合不能为空。");
        }

        var values = new List<FilterValue>();
        while (true)
        {
            values.Add(ParseValue());
            if (_current.Kind == FilterTokenKind.Comma)
            {
                Advance();
                continue;
            }

            if (_current.Kind == FilterTokenKind.RBrace)
            {
                Advance();
                return new SetExpr(field, op, values);
            }

            throw Syntax("集合中期望 ',' 或 '}'。");
        }
    }

    private FilterValue ParseValue()
    {
        var token = _current;
        switch (token.Kind)
        {
            case FilterTokenKind.String:
            case FilterTokenKind.Identifier:
                Advance();
                return new FilterValue(FilterValueKind.String, token.Text);
            case FilterTokenKind.Number:
                Advance();
                return new FilterValue(FilterValueKind.Number, token.Text, token.Number);
            case FilterTokenKind.IpAddress:
                Advance();
                return new FilterValue(FilterValueKind.IpAddress, token.Text);
            case FilterTokenKind.True:
            case FilterTokenKind.False:
                Advance();
                return new FilterValue(FilterValueKind.Boolean, token.Kind == FilterTokenKind.True ? "true" : "false", Boolean: token.Kind == FilterTokenKind.True);
            default:
                throw Syntax($"期望字面量值，但遇到 '{token.Text}'。");
        }
    }

    private bool TryReadOperator(out CompareOperator op)
    {
        op = _current.Kind switch
        {
            FilterTokenKind.Eq => CompareOperator.Eq,
            FilterTokenKind.Ne => CompareOperator.Ne,
            FilterTokenKind.Lt => CompareOperator.Lt,
            FilterTokenKind.Le => CompareOperator.Le,
            FilterTokenKind.Gt => CompareOperator.Gt,
            FilterTokenKind.Ge => CompareOperator.Ge,
            FilterTokenKind.Contains => CompareOperator.Contains,
            FilterTokenKind.Matches => CompareOperator.Matches,
            FilterTokenKind.StartsWith => CompareOperator.StartsWith,
            FilterTokenKind.EndsWith => CompareOperator.EndsWith,
            _ => default,
        };
        var matched = _current.Kind is FilterTokenKind.Eq or FilterTokenKind.Ne or FilterTokenKind.Lt or FilterTokenKind.Le
            or FilterTokenKind.Gt or FilterTokenKind.Ge or FilterTokenKind.Contains or FilterTokenKind.Matches
            or FilterTokenKind.StartsWith or FilterTokenKind.EndsWith;
        if (matched)
        {
            Advance();
        }

        return matched;
    }

    private void Expect(FilterTokenKind kind, string message)
    {
        if (_current.Kind != kind)
        {
            throw Syntax(message);
        }

        Advance();
    }

    private void Advance()
    {
        if (_peeked is { } peeked)
        {
            _current = peeked;
            _peeked = null;
            return;
        }

        _current = _lexer.Next();
    }

    private FilterToken Peek() => _peeked ??= _lexer.Next();

    private FilterParseException Syntax(string message) =>
        new(new FilterError(_current.Position, Math.Max(_current.Length, 1), message));
}
