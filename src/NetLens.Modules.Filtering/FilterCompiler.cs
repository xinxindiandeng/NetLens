namespace NetLens.Modules.Filtering;

using System.Text.RegularExpressions;
using NetLens.Kernel.Contracts;

/// <summary>编译结果：成功携带谓词，失败携带 <see cref="FilterError"/>。</summary>
public sealed record FilterCompileResult(ICompiledFilter? Filter, FilterError? Error)
{
    /// <summary>是否成功。</summary>
    public bool IsSuccess => Filter is not null;

    /// <summary>成功结果。</summary>
    public static FilterCompileResult Success(ICompiledFilter filter) => new(filter, null);

    /// <summary>失败结果。</summary>
    public static FilterCompileResult Failure(FilterError error) => new(null, error);
}

/// <summary>过滤器编译器：解析 → 字段/正则校验 → 解释执行谓词 → 表达式缓存（线程安全）。</summary>
public sealed class FilterCompiler
{
    private static readonly TimeSpan RegexValidationTimeout = TimeSpan.FromMilliseconds(200);

    private readonly FilterFieldRegistry _fields;
    private readonly DisplayFilterParser _parser;
    private readonly Dictionary<string, ICompiledFilter> _cache = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <summary>构造编译器。</summary>
    public FilterCompiler(FilterFieldRegistry fields, int cacheCapacity = 256)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentOutOfRangeException.ThrowIfLessThan(cacheCapacity, 1);
        _fields = fields;
        _parser = new DisplayFilterParser(fields);
        CacheCapacity = cacheCapacity;
    }

    /// <summary>表达式缓存容量。</summary>
    public int CacheCapacity { get; }

    /// <summary>编译表达式字符串（带缓存）。</summary>
    public FilterCompileResult Compile(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return FilterCompileResult.Failure(new FilterError(0, 0, "过滤表达式不能为空。", Code: "filter.empty"));
        }

        lock (_gate)
        {
            if (_cache.TryGetValue(expression, out var cached))
            {
                return FilterCompileResult.Success(cached);
            }
        }

        if (!_parser.TryParse(expression, out var ast, out var parseError))
        {
            return FilterCompileResult.Failure(parseError!);
        }

        var validationError = Validate(ast!);
        if (validationError is not null)
        {
            return FilterCompileResult.Failure(validationError);
        }

        var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectFields(ast!, referenced);
        var filter = new InterpretedFilter(expression, ast!, _fields, referenced);
        lock (_gate)
        {
            if (_cache.Count >= CacheCapacity)
            {
                _cache.Clear();
            }

            _cache[expression] = filter;
        }

        return FilterCompileResult.Success(filter);
    }

    private FilterError? Validate(FilterExpression expression)
    {
        switch (expression)
        {
            case AndExpr and:
                return Validate(and.Left) ?? Validate(and.Right);
            case OrExpr or:
                return Validate(or.Left) ?? Validate(or.Right);
            case NotExpr not:
                return Validate(not.Operand);
            case CompareExpr compare:
                if (!_fields.TryResolve(compare.Field, out _, out _))
                {
                    return UnknownField(compare.Field);
                }

                return compare.Op == CompareOperator.Matches ? ValidateRegex(compare.Value.Raw) : null;
            case SetExpr set:
                if (!_fields.TryResolve(set.Field, out _, out _))
                {
                    return UnknownField(set.Field);
                }

                return null;
            default:
                return null;
        }
    }

    private static FilterError? ValidateRegex(string pattern)
    {
        try
        {
            _ = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexValidationTimeout);
            return null;
        }
        catch (ArgumentException ex)
        {
            return new FilterError(0, pattern.Length, $"正则表达式非法：{ex.Message}", Code: "filter.regex");
        }
    }

    private static FilterError UnknownField(string field) =>
        new(0, field.Length, $"未知过滤字段：{field}。", Hint: "使用内置字段（如 ip.src、tcp.port、http.request.method、pkt.app）或协议名（如 http、dns、tcp）。", Code: "filter.unknown_field");

    private static void CollectFields(FilterExpression expression, HashSet<string> fields)
    {
        switch (expression)
        {
            case AndExpr and:
                CollectFields(and.Left, fields);
                CollectFields(and.Right, fields);
                break;
            case OrExpr or:
                CollectFields(or.Left, fields);
                CollectFields(or.Right, fields);
                break;
            case NotExpr not:
                CollectFields(not.Operand, fields);
                break;
            case CompareExpr compare:
                fields.Add(compare.Field);
                break;
            case SetExpr set:
                fields.Add(set.Field);
                break;
        }
    }
}
