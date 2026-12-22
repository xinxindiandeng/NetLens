namespace NetLens.Kernel.Boundary;

/// <summary>绑定选择（主文档 §3.7.1）。</summary>
public enum BindingMode
{
    /// <summary>进程内实现。</summary>
    InProc,

    /// <summary>进程外实现。</summary>
    OutOfProc,

    /// <summary>自动选择。</summary>
    Auto,
}
