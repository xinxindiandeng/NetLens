namespace NetLens.Cli.Parsing;

/// <summary>一次解析成功后的调用描述：命令名、位置参数与规范化后的选项集合。</summary>
public sealed class CliInvocation
{
    private readonly Dictionary<string, List<string?>> _options;

    internal CliInvocation(string commandName, IReadOnlyList<string> positionals, Dictionary<string, List<string?>> options)
    {
        CommandName = commandName;
        Positionals = positionals;
        _options = options;
    }

    /// <summary>规范命令名。</summary>
    public string CommandName { get; }

    /// <summary>位置参数（按出现顺序）。</summary>
    public IReadOnlyList<string> Positionals { get; }

    /// <summary>指定选项是否出现过（开关或带值选项均适用）。</summary>
    public bool Has(string optionName) => _options.ContainsKey(optionName);

    /// <summary>开关选项是否为真（最后一次出现且不带值）。</summary>
    public bool Flag(string optionName) =>
        _options.TryGetValue(optionName, out var values) && values.Count > 0 && values[^1] is null;

    /// <summary>取带值选项最后一次出现的值；未出现或为开关时返回 <c>null</c>。</summary>
    public string? GetOption(string optionName) =>
        _options.TryGetValue(optionName, out var values) && values.Count > 0 ? values[^1] : null;

    /// <summary>取可重复选项的全部取值。</summary>
    public IReadOnlyList<string?> GetAll(string optionName) =>
        _options.TryGetValue(optionName, out var values) ? values : Array.Empty<string?>();
}
