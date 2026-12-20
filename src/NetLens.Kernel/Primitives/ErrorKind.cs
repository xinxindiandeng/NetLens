namespace NetLens.Kernel.Primitives;

/// <summary>统一错误种类，用于替代异常继承树（主文档 §3.1）。</summary>
public enum ErrorKind
{
    Validation,
    NotFound,
    Permission,
    Unsupported,
    Timeout,
    Network,
    Storage,
    Ai,
    Cancelled,
    Internal,
}
