namespace NetLens.Cli.Parsing;

/// <summary>命令行选项规格：名称统一带前缀（长选项 <c>--name</c>，短选项 <c>-x</c>），帮助文案用本地化资源键。</summary>
/// <param name="Name">规范名称（如 <c>--limit</c>），解析结果也以该名称作为键。</param>
/// <param name="Short">可选短选项（如 <c>-h</c>）。</param>
/// <param name="IsFlag">是否为布尔开关（不带取值）。</param>
/// <param name="Repeatable">是否允许重复出现（多次取值全部保留；否则后者覆盖前者）。</param>
/// <param name="ValueName">帮助中显示的取值占位符（如 <c>&lt;N&gt;</c>）。</param>
/// <param name="HelpKey">选项说明的本地化资源键。</param>
/// <param name="DefaultValue">默认值说明（仅作文档用途，命令自行给出默认行为）。</param>
public sealed record CliOptionSpec(
    string Name,
    string? Short = null,
    bool IsFlag = false,
    bool Repeatable = false,
    string? ValueName = null,
    string? HelpKey = null,
    string? DefaultValue = null);
