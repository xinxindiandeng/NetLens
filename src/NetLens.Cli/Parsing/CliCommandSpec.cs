namespace NetLens.Cli.Parsing;

/// <summary>子命令规格：声明参数、选项、示例与别名，供解析器校验与帮助输出共用。</summary>
public sealed record CliCommandSpec(
    string Name,
    string SummaryKey,
    IReadOnlyList<CliArgumentSpec> Arguments,
    IReadOnlyList<CliOptionSpec> Options,
    IReadOnlyList<string>? Examples = null,
    IReadOnlyList<string>? Aliases = null);
