namespace NetLens.Cli.Parsing;

/// <summary>
/// 命令词解析结果：命中时 <see cref="Command"/> 非空；未命中但有多个前缀候选时 <see cref="Candidates"/> 非空（歧义）；两者皆空表示未知命令。
/// </summary>
/// <param name="Command">解析到的唯一命令（规范名已由 <see cref="CliCommandSpec.Name"/> 给出）。</param>
/// <param name="Candidates">有歧义时按命令目录顺序列出的候选规范名（去重）；无歧义时为空。</param>
public sealed record CliCommandLookup(CliCommandSpec? Command, IReadOnlyList<string> Candidates)
{
    /// <summary>是否存在多个前缀候选（需要用户补全命令名）。</summary>
    public bool IsAmbiguous => Command is null && Candidates.Count > 0;
}
