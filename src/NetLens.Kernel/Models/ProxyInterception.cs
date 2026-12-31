namespace NetLens.Kernel.Models;

/// <summary>转发侧规则闸结果：重定向目标（连接目标改写）与断点暂停请求。</summary>
public sealed record ProxyInterception
{
    /// <summary>无重定向、无断点（按原目标连接、原样转发）。</summary>
    public static ProxyInterception None { get; } = new();

    /// <summary>重定向后的上游主机（空 = 不重定向）。</summary>
    public string? RedirectHost { get; init; }

    /// <summary>重定向后的上游端口（与 <see cref="RedirectHost"/> 成对有效）。</summary>
    public int RedirectPort { get; init; }

    /// <summary>命中的断点等待请求（空 = 不暂停）。</summary>
    public BreakpointRequest? Pause { get; init; }

    /// <summary>是否命中重定向。</summary>
    public bool HasRedirect => !string.IsNullOrEmpty(RedirectHost) && RedirectPort > 0;

    /// <summary>是否命中断点。</summary>
    public bool HasPause => Pause is not null;
}
