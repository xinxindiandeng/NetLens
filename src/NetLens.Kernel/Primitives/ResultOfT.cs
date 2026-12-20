namespace NetLens.Kernel.Primitives;

/// <summary>带值结果：成功时携带 <typeparamref name="T"/>，失败时携带 <see cref="ErrorInfo"/>。</summary>
public readonly struct Result<T> : IEquatable<Result<T>>
{
    private readonly T? _value;

    private Result(T value)
    {
        _value = value;
        IsSuccess = true;
        Error = null;
    }

    private Result(ErrorInfo error)
    {
        _value = default;
        IsSuccess = false;
        Error = error;
    }

    /// <summary>是否成功。</summary>
    public bool IsSuccess { get; }

    /// <summary>成功时的值；失败时为 <c>default</c>。</summary>
    public T? Value => _value;

    /// <summary>失败时的错误信息；成功时为 <c>null</c>。</summary>
    public ErrorInfo? Error { get; }

    /// <summary>构造成功结果。</summary>
    public static Result<T> Success(T value) => new(value);

    /// <summary>构造失败结果。</summary>
    public static Result<T> Failure(ErrorInfo error) => new(error);

    /// <summary>按成功/失败分支取值。</summary>
    public TOut Match<TOut>(Func<T, TOut> onSuccess, Func<ErrorInfo, TOut> onFailure) =>
        IsSuccess && Error is null ? onSuccess(_value!) : onFailure(Error!);

    /// <summary>成功时映射值，失败时透传错误。</summary>
    public Result<TOut> Map<TOut>(Func<T, TOut> map) =>
        IsSuccess && Error is null
            ? Result<TOut>.Success(map(_value!))
            : Result<TOut>.Failure(Error!);

    /// <inheritdoc />
    public bool Equals(Result<T> other) =>
        IsSuccess == other.IsSuccess && EqualityComparer<ErrorInfo?>.Default.Equals(Error, other.Error) &&
        (IsSuccess is false || EqualityComparer<T?>.Default.Equals(_value, other._value));

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Result<T> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(IsSuccess, _value, Error);

    /// <summary>相等运算符。</summary>
    public static bool operator ==(Result<T> left, Result<T> right) => left.Equals(right);

    /// <summary>不等运算符。</summary>
    public static bool operator !=(Result<T> left, Result<T> right) => !left.Equals(right);
}
