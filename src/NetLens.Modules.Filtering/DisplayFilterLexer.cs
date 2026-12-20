namespace NetLens.Modules.Filtering;

/// <summary>过滤器词法单元类别。</summary>
public enum FilterTokenKind
{
    End,
    Identifier,
    String,
    Number,
    IpAddress,
    True,
    False,
    LParen,
    RParen,
    LBrace,
    RBrace,
    Comma,
    And,
    Or,
    Not,
    Eq,
    Ne,
    Lt,
    Le,
    Gt,
    Ge,
    Contains,
    Matches,
    StartsWith,
    EndsWith,
    In,
}

/// <summary>过滤器词法单元。</summary>
public readonly record struct FilterToken(FilterTokenKind Kind, string Text, int Position, int Length, double Number = 0);

/// <summary>显示过滤器词法分析器：标识符/字符串/数字/IP 与逻辑比较运算符。</summary>
public sealed class DisplayFilterLexer
{
    private readonly string _input;
    private int _position;

    /// <summary>构造词法分析器。</summary>
    public DisplayFilterLexer(string input)
    {
        _input = input ?? string.Empty;
    }

    /// <summary>当前扫描位置。</summary>
    public int Position => _position;

    /// <summary>读取下一个词法单元；结束返回 <see cref="FilterTokenKind.End"/>。</summary>
    public FilterToken Next()
    {
        SkipWhitespace();
        if (_position >= _input.Length)
        {
            return new FilterToken(FilterTokenKind.End, string.Empty, _position, 0);
        }

        var start = _position;
        var current = _input[_position];
        switch (current)
        {
            case '(':
                _position++;
                return new FilterToken(FilterTokenKind.LParen, "(", start, 1);
            case ')':
                _position++;
                return new FilterToken(FilterTokenKind.RParen, ")", start, 1);
            case '{':
                _position++;
                return new FilterToken(FilterTokenKind.LBrace, "{", start, 1);
            case '}':
                _position++;
                return new FilterToken(FilterTokenKind.RBrace, "}", start, 1);
            case ',':
                _position++;
                return new FilterToken(FilterTokenKind.Comma, ",", start, 1);
            case '&':
                if (PeekChar(1) == '&')
                {
                    _position += 2;
                    return new FilterToken(FilterTokenKind.And, "&&", start, 2);
                }

                throw Invalid(start, 1, "单个 '&' 非法，逻辑与应写作 '&&' 或 'and'。");
            case '|':
                if (PeekChar(1) == '|')
                {
                    _position += 2;
                    return new FilterToken(FilterTokenKind.Or, "||", start, 2);
                }

                throw Invalid(start, 1, "单个 '|' 非法，逻辑或应写作 '||' 或 'or'。");
            case '!':
                if (PeekChar(1) == '=')
                {
                    _position += 2;
                    return new FilterToken(FilterTokenKind.Ne, "!=", start, 2);
                }

                _position++;
                return new FilterToken(FilterTokenKind.Not, "!", start, 1);
            case '=':
                _position += PeekChar(1) == '=' ? 2 : 1;
                return new FilterToken(FilterTokenKind.Eq, "==", start, _position - start);
            case '<':
                if (PeekChar(1) == '=')
                {
                    _position += 2;
                    return new FilterToken(FilterTokenKind.Le, "<=", start, 2);
                }

                _position++;
                return new FilterToken(FilterTokenKind.Lt, "<", start, 1);
            case '>':
                if (PeekChar(1) == '=')
                {
                    _position += 2;
                    return new FilterToken(FilterTokenKind.Ge, ">=", start, 2);
                }

                _position++;
                return new FilterToken(FilterTokenKind.Gt, ">", start, 1);
            case '"':
                return ReadString(start);
        }

        if (char.IsDigit(current))
        {
            return ReadNumberOrIp(start);
        }

        if (char.IsLetter(current) || current == '_')
        {
            return ReadIdentifier(start);
        }

        throw Invalid(start, 1, $"无法识别的字符 '{current}'。");
    }

    /// <summary>一次性读取全部词法单元（不含结束标记）。</summary>
    public IReadOnlyList<FilterToken> Tokenize()
    {
        var tokens = new List<FilterToken>();
        while (true)
        {
            var token = Next();
            if (token.Kind == FilterTokenKind.End)
            {
                return tokens;
            }

            tokens.Add(token);
        }
    }

    private FilterToken ReadString(int start)
    {
        _position++;
        var builder = new System.Text.StringBuilder();
        while (_position < _input.Length)
        {
            var current = _input[_position];
            if (current == '\\' && _position + 1 < _input.Length)
            {
                builder.Append(_input[_position + 1]);
                _position += 2;
                continue;
            }

            if (current == '"')
            {
                _position++;
                return new FilterToken(FilterTokenKind.String, builder.ToString(), start, _position - start);
            }

            builder.Append(current);
            _position++;
        }

        throw Invalid(start, _input.Length - start, "字符串缺少结束引号 '\"'。");
    }

    private FilterToken ReadNumberOrIp(int start)
    {
        var dots = 0;
        while (_position < _input.Length && (char.IsDigit(_input[_position]) || _input[_position] == '.'))
        {
            if (_input[_position] == '.')
            {
                dots++;
            }

            _position++;
        }

        if (_position < _input.Length && (char.IsLetter(_input[_position]) || _input[_position] == '_'))
        {
            throw Invalid(start, _position - start, "数字后不能紧跟字母。");
        }

        var text = _input[start.._position];
        if (dots >= 2)
        {
            if (!System.Net.IPAddress.TryParse(text, out _))
            {
                throw Invalid(start, text.Length, $"非法 IP 地址：{text}。");
            }

            return new FilterToken(FilterTokenKind.IpAddress, text, start, text.Length);
        }

        if (!double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number))
        {
            throw Invalid(start, text.Length, $"非法数字：{text}。");
        }

        return new FilterToken(FilterTokenKind.Number, text, start, text.Length, number);
    }

    private FilterToken ReadIdentifier(int start)
    {
        while (_position < _input.Length && (char.IsLetterOrDigit(_input[_position]) || _input[_position] is '_' or '.'))
        {
            _position++;
        }

        var text = _input[start.._position];
        var kind = text.ToLowerInvariant() switch
        {
            "and" => FilterTokenKind.And,
            "or" => FilterTokenKind.Or,
            "not" => FilterTokenKind.Not,
            "in" => FilterTokenKind.In,
            "contains" => FilterTokenKind.Contains,
            "matches" => FilterTokenKind.Matches,
            "startswith" => FilterTokenKind.StartsWith,
            "endswith" => FilterTokenKind.EndsWith,
            "true" => FilterTokenKind.True,
            "false" => FilterTokenKind.False,
            _ => FilterTokenKind.Identifier,
        };
        return new FilterToken(kind, text, start, text.Length);
    }

    private void SkipWhitespace()
    {
        while (_position < _input.Length && char.IsWhiteSpace(_input[_position]))
        {
            _position++;
        }
    }

    private char PeekChar(int offset)
    {
        var index = _position + offset;
        return index < _input.Length ? _input[index] : '\0';
    }

    private static FilterParseException Invalid(int position, int length, string message) =>
        new(new FilterError(position, length, message));
}
