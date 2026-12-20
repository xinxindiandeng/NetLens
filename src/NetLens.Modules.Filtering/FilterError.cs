namespace NetLens.Modules.Filtering;

/// <summary>过滤表达式错误（位置、长度、说明与错误码）。</summary>
public sealed record FilterError(int Position, int Length, string Message, string? Hint = null, string Code = "filter.syntax");

/// <summary>内部解析异常：仅承载 <see cref="FilterError"/>，由 <c>TryParse</c> 转成返回值。</summary>
internal sealed class FilterParseException : Exception
{
    public FilterParseException(FilterError error)
        : base(error.Message)
    {
        Error = error;
    }

    public FilterError Error { get; }
}
