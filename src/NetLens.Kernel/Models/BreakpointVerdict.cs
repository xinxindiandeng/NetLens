namespace NetLens.Kernel.Models;

/// <summary>断点结束方式。</summary>
public enum BreakpointVerdict
{
    /// <summary>用户或调用方放行（可带修改）。</summary>
    Resume,

    /// <summary>中止该请求（不放行）。</summary>
    Abort,

    /// <summary>等待超时，自动放行原请求。</summary>
    Timeout,
}
