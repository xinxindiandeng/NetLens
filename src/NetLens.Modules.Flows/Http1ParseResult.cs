namespace NetLens.Modules.Flows;

/// <summary>HTTP/1.x 解析步骤结果。</summary>
public sealed record Http1ParseResult(Http1ParseStatus Status, Http1Message? Message, string? Error)
{
    /// <summary>构造失败结果。</summary>
    public static Http1ParseResult Fail(string error) => new(Http1ParseStatus.Error, null, error);

    /// <summary>构造数据不足结果。</summary>
    public static Http1ParseResult NeedMore { get; } = new(Http1ParseStatus.Incomplete, null, null);
}
