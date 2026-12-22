namespace NetLens.Kernel.Models;

/// <summary>规则组合条件（可嵌套；全部字段为空表示匹配任意流量）。</summary>
public sealed record RuleCondition
{
    /// <summary>主机通配模式（<c>*</c> 任意串、<c>?</c> 单字符；不区分大小写）。</summary>
    public string? HostPattern { get; init; }

    /// <summary>HTTP 方法（不区分大小写，<c>*</c> 任意）。</summary>
    public string? Method { get; init; }

    /// <summary>请求路径正则（匹配 Path + QueryString）。</summary>
    public string? PathRegex { get; init; }

    /// <summary>请求头条件（全部满足）。</summary>
    public IReadOnlyList<HeaderCondition>? RequestHeaders { get; init; }

    /// <summary>响应头条件（全部满足）。</summary>
    public IReadOnlyList<HeaderCondition>? ResponseHeaders { get; init; }

    /// <summary>请求体正则。</summary>
    public string? RequestBodyRegex { get; init; }

    /// <summary>响应体正则。</summary>
    public string? ResponseBodyRegex { get; init; }

    /// <summary>响应状态码下限。</summary>
    public int? MinStatus { get; init; }

    /// <summary>响应状态码上限。</summary>
    public int? MaxStatus { get; init; }

    /// <summary>原始载荷正则（原始包平面 / 文本载荷）。</summary>
    public string? PayloadRegex { get; init; }

    /// <summary>包最小字节长度。</summary>
    public int? MinPacketSize { get; init; }

    /// <summary>包最大字节长度。</summary>
    public int? MaxPacketSize { get; init; }

    /// <summary>与当前条件同时成立的子条件。</summary>
    public RuleCondition? And { get; init; }

    /// <summary>与当前条件任一成立的子条件。</summary>
    public RuleCondition? Or { get; init; }

    /// <summary>对子条件取反。</summary>
    public RuleCondition? Not { get; init; }
}
