namespace NetLens.Kernel.Primitives;

using NetLens.Kernel.Errors;

/// <summary>统一错误载体：可预期的失败用返回值携带，不依赖异常流控。</summary>
public sealed record ErrorInfo(
    ErrorKind Kind,
    string Code,
    string Message,
    string? Hint = null,
    IReadOnlyDictionary<string, object>? Context = null,
    bool Retryable = false)
{
    /// <summary>把错误转换为 <see cref="NetLensException"/>，仅用于必须抛异常的系统边界。</summary>
    public NetLensException ToException() => new(this);
}
