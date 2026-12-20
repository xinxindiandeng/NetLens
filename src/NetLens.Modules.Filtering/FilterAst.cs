namespace NetLens.Modules.Filtering;

/// <summary>显示过滤器抽象语法树（封闭数据联合）。</summary>
public abstract record FilterExpression;

/// <summary>逻辑与。</summary>
public sealed record AndExpr(FilterExpression Left, FilterExpression Right) : FilterExpression;

/// <summary>逻辑或。</summary>
public sealed record OrExpr(FilterExpression Left, FilterExpression Right) : FilterExpression;

/// <summary>逻辑非。</summary>
public sealed record NotExpr(FilterExpression Operand) : FilterExpression;

/// <summary>字段比较（如 <c>tcp.port == 80</c>）。</summary>
public sealed record CompareExpr(string Field, CompareOperator Op, FilterValue Value) : FilterExpression;

/// <summary>集合匹配（<c>in {80, 443}</c> / <c>not in {...}</c>）。</summary>
public sealed record SetExpr(string Field, SetOperator Op, IReadOnlyList<FilterValue> Values) : FilterExpression;

/// <summary>比较运算符。</summary>
public enum CompareOperator
{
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
}

/// <summary>集合运算符。</summary>
public enum SetOperator
{
    In,
    NotIn,
}

/// <summary>字面量值类别。</summary>
public enum FilterValueKind
{
    String,
    Number,
    Boolean,
    IpAddress,
}

/// <summary>表达式字面量。</summary>
public sealed record FilterValue(FilterValueKind Kind, string Raw, double Number = 0, bool Boolean = false);
