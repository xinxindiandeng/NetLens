namespace NetLens.Cli.Parsing;

/// <summary>解析错误：键为本地化资源键，<see cref="Detail"/> / <see cref="Detail2"/> 依次作为 <c>{0}</c> / <c>{1}</c> 参数（选项名/参数名/多余词/候选命令列表）。</summary>
public sealed record CliParseError(string Key, string? Detail = null, string? Detail2 = null);

/// <summary>解析结果（帮助请求 / 解析错误 / 成功调用三者互斥）。</summary>
public sealed class CliParseOutcome
{
    private CliParseOutcome()
    {
    }

    /// <summary>是否请求显示帮助。</summary>
    public bool HelpRequested { get; private init; }

    /// <summary>帮助目标命令名（<c>null</c> 表示总体帮助）。</summary>
    public string? HelpCommand { get; private init; }

    /// <summary>解析成功后的调用描述。</summary>
    public CliInvocation? Invocation { get; private init; }

    /// <summary>解析失败时的错误。</summary>
    public CliParseError? Error { get; private init; }

    /// <summary>构造帮助结果。</summary>
    public static CliParseOutcome Help(string? command) => new() { HelpRequested = true, HelpCommand = command };

    /// <summary>构造解析失败结果。</summary>
    public static CliParseOutcome Fail(string key, string? detail = null, string? detail2 = null) =>
        new() { Error = new CliParseError(key, detail, detail2) };

    /// <summary>构造成功结果。</summary>
    public static CliParseOutcome Ok(CliInvocation invocation) => new() { Invocation = invocation };
}
