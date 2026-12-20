namespace NetLens.Kernel.Errors;

using NetLens.Kernel.Primitives;

/// <summary>唯一异常类型：只承载 <see cref="ErrorInfo"/>，用于必须抛异常的系统边界。</summary>
public sealed class NetLensException : Exception
{
    /// <summary>由错误信息构造异常。</summary>
    public NetLensException(ErrorInfo error)
        : base(error.Message)
    {
        Error = error;
    }

    /// <summary>由错误信息与内部异常构造异常。</summary>
    public NetLensException(ErrorInfo error, Exception innerException)
        : base(error.Message, innerException)
    {
        Error = error;
    }

    /// <summary>结构化错误。</summary>
    public ErrorInfo Error { get; }

    /// <summary>错误码（如 <c>DIS-2001</c> 或 <c>kernel.byte_reader.underflow</c>）。</summary>
    public string Code => Error.Code;

    /// <summary>是否可重试。</summary>
    public bool Retryable => Error.Retryable;
}
