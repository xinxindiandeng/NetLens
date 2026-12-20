namespace NetLens.Cli.Parsing;

/// <summary>位置参数规格。</summary>
/// <param name="Name">参数占位名（帮助中渲染为 <c>&lt;name&gt;</c>）。</param>
/// <param name="Required">是否必填。</param>
/// <param name="HelpKey">参数说明的本地化资源键。</param>
public sealed record CliArgumentSpec(string Name, bool Required = true, string? HelpKey = null);
