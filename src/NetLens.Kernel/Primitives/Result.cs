namespace NetLens.Kernel.Primitives;

/// <summary>无值结果：成功或携带 <see cref="ErrorInfo"/> 的失败。</summary>
public readonly struct Result : IEquatable<Result>
{
    private Result(ErrorInfo? error)
    {
        Error = error;
    }

    /// <summary>是否成功。</summary>
    public bool IsSuccess => Error is null;

    /// <summary>失败时的错误信息；成功时为 <c>null</c>。</summary>
    public ErrorInfo? Error { get; }

    /// <summary>构造成功结果。</summary>
    public static Result Ok() => new(null);

    /// <summary>构造失败结果。</summary>
    public static Result Fail(ErrorInfo error) => new(error);

    /// <summary>按成功/失败分支取值。</summary>
    public TOut Match<TOut>(Func<TOut> onSuccess, Func<ErrorInfo, TOut> onFailure) =>
        Error is null ? onSuccess() : onFailure(Error);

    /// <inheritdoc />
    public bool Equals(Result other) => Equals(Error, other.Error);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Result other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Error?.GetHashCode() ?? 0;

    /// <summary>相等运算符。</summary>
    public static bool operator ==(Result left, Result right) => left.Equals(right);

    /// <summary>不等运算符。</summary>
    public static bool operator !=(Result left, Result right) => !left.Equals(right);
}
