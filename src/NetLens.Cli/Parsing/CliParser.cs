namespace NetLens.Cli.Parsing;

/// <summary>
/// 自研轻量命令行解析器（约 300 行，零第三方依赖）：
/// 支持 <c>--opt value</c>、<c>--opt=value</c>、短选项、布尔开关、可重复选项、<c>--</c> 终止选项解析，
/// 全局选项可出现在命令前后任意位置，命令词支持别名与无歧义前缀简写（如 <c>cap</c> → <c>capture</c>，<c>ls</c> → <c>list</c>），
/// 并对未知选项/缺值/参数数量/歧义命令给出本地化错误键。
/// </summary>
public static class CliParser
{
    private static readonly string[] HelpTokens = ["-h", "--help", "-?"];

    /// <summary>解析命令行。</summary>
    /// <param name="args">原始参数（不含程序名）。</param>
    /// <param name="commands">已注册命令规格。</param>
    /// <param name="globalOptions">全局选项规格（任何命令均可用）。</param>
    public static CliParseOutcome Parse(string[] args, IReadOnlyList<CliCommandSpec> commands, IReadOnlyList<CliOptionSpec> globalOptions)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(globalOptions);

        if (args.Length == 0)
        {
            return CliParseOutcome.Help(null);
        }

        // 1) 找到命令词的位置：跳过前置全局选项及其取值（如 --db path import file）。
        var commandIndex = FindCommandIndex(args, globalOptions);

        // 2) 帮助开关优先级最高：出现在任意位置都直接输出帮助，不校验其他参数。
        if (args.Any(IsHelpToken))
        {
            return ResolveHelpRequest(args, commandIndex, commands);
        }

        // 3) 没有命令词：先校验全局选项本身，再报缺少命令。
        if (commandIndex < 0 || commandIndex >= args.Length)
        {
            return ValidateNoCommand(args, globalOptions);
        }

        var commandToken = args[commandIndex];

        // 4) 解析命令词：精确名 → 显式别名 → 唯一前缀（忽略大小写）；歧义与未知命令分别给出可定位的错误。
        var lookup = ResolveCommand(commands, commandToken);

        // 4.1) help 子命令（含别名 h/? 与前缀）：help 或 help <command>，目标命令同样支持别名/前缀。
        //      目录未注册 help 时（自定义命令集合）仍按字面量 help 兜底，保持解析器可独立使用。
        var isHelpCommand = lookup.Command is { } resolved
            ? string.Equals(resolved.Name, "help", StringComparison.Ordinal)
            : string.Equals(commandToken, "help", StringComparison.OrdinalIgnoreCase);
        if (isHelpCommand)
        {
            var target = commandIndex + 1 < args.Length && !IsOptionToken(args[commandIndex + 1]) ? args[commandIndex + 1] : null;
            return target is null ? CliParseOutcome.Help(null) : ResolveHelpForName(commands, target);
        }

        if (lookup.Command is null)
        {
            return lookup.IsAmbiguous
                ? CliParseOutcome.Fail("App.AmbiguousCommand", commandToken, string.Join(", ", lookup.Candidates))
                : CliParseOutcome.Fail("App.UnknownCommand", commandToken);
        }

        var command = lookup.Command;

        // 5) 合并选项规格（命令选项 + 全局选项），逐词解析。
        var specs = new List<CliOptionSpec>(globalOptions.Count + command.Options.Count);
        specs.AddRange(globalOptions);
        specs.AddRange(command.Options);

        var positionals = new List<string>();
        var options = new Dictionary<string, List<string?>>(StringComparer.Ordinal);
        var endOfOptions = false;
        for (var i = 0; i < args.Length; i++)
        {
            if (i == commandIndex)
            {
                continue;
            }

            var token = args[i];
            if (!endOfOptions && token == "--")
            {
                endOfOptions = true;
                continue;
            }

            if (endOfOptions || !IsOptionToken(token))
            {
                positionals.Add(token);
                continue;
            }

            var (spec, inline) = MatchOption(token, specs);
            if (spec is null)
            {
                return CliParseOutcome.Fail("Parse.UnknownOption", OptionHead(token));
            }

            if (spec.IsFlag)
            {
                if (inline is not null)
                {
                    return CliParseOutcome.Fail("Parse.UnexpectedValue", spec.Name);
                }

                Store(options, spec, null);
                continue;
            }

            string value;
            if (inline is not null)
            {
                value = inline;
            }
            else
            {
                // 下一个词缺失或本身是已知选项时判定为缺值，避免把 --limit --show 误解析成 limit="--show"。
                if (i + 1 >= args.Length || IsKnownOptionToken(args[i + 1], specs))
                {
                    return CliParseOutcome.Fail("Parse.MissingValue", spec.Name);
                }

                value = args[++i];
            }

            Store(options, spec, value);
        }

        // 6) 位置参数数量校验：先报缺失的必填参数，再报多余参数。
        var requiredCount = command.Arguments.Count(argument => argument.Required);
        if (positionals.Count < requiredCount)
        {
            var missing = command.Arguments.First(argument => argument.Required && command.Arguments.ToList().IndexOf(argument) >= positionals.Count);
            return CliParseOutcome.Fail("Parse.MissingArgument", missing.Name);
        }

        if (positionals.Count > command.Arguments.Count)
        {
            return CliParseOutcome.Fail("Parse.TooManyArguments", positionals[command.Arguments.Count]);
        }

        return CliParseOutcome.Ok(new CliInvocation(command.Name, positionals, options));
    }

    /// <summary>按名称、别名或唯一前缀查找命令（忽略大小写）；有歧义或未找到时返回 <c>null</c>（需要候选时用 <see cref="ResolveCommand"/>）。</summary>
    public static CliCommandSpec? FindCommand(IReadOnlyList<CliCommandSpec> commands, string name) =>
        ResolveCommand(commands, name).Command;

    /// <summary>
    /// 解析命令词：先精确匹配规范名，再匹配显式别名，最后做<b>唯一前缀</b>匹配（同时比较规范名与别名，忽略大小写）。
    /// 多个命令同时命中前缀时返回候选列表（歧义，不任选其一），空词或零命中返回未找到。
    /// </summary>
    public static CliCommandLookup ResolveCommand(IReadOnlyList<CliCommandSpec> commands, string token)
    {
        ArgumentNullException.ThrowIfNull(commands);
        if (string.IsNullOrEmpty(token))
        {
            return new CliCommandLookup(null, []);
        }

        foreach (var command in commands)
        {
            if (string.Equals(command.Name, token, StringComparison.OrdinalIgnoreCase) ||
                (command.Aliases is { } aliases && aliases.Any(alias => string.Equals(alias, token, StringComparison.OrdinalIgnoreCase))))
            {
                return new CliCommandLookup(command, []);
            }
        }

        List<CliCommandSpec>? matches = null;
        foreach (var command in commands)
        {
            var prefixHit = IsPrefix(command.Name, token) || (command.Aliases is { } aliases && aliases.Any(alias => IsPrefix(alias, token)));
            if (!prefixHit)
            {
                continue;
            }

            (matches ??= []).Add(command);
        }

        return matches switch
        {
            null => new CliCommandLookup(null, []),
            [var single] => new CliCommandLookup(single, []),
            // 候选按名称排序（与目录声明顺序无关），提示稳定且便于用户照抄补全。
            _ => new CliCommandLookup(null, [.. matches.Select(command => command.Name).OrderBy(name => name, StringComparer.Ordinal)]),
        };
    }

    private static bool IsPrefix(string value, string prefix) => value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    private static CliParseOutcome ResolveHelpRequest(string[] args, int commandIndex, IReadOnlyList<CliCommandSpec> commands)
    {
        if (commandIndex < 0 || commandIndex >= args.Length)
        {
            return CliParseOutcome.Help(null);
        }

        var token = args[commandIndex];
        var lookup = ResolveCommand(commands, token);
        var isHelpCommand = lookup.Command is { } resolved
            ? string.Equals(resolved.Name, "help", StringComparison.Ordinal)
            : string.Equals(token, "help", StringComparison.OrdinalIgnoreCase);
        if (isHelpCommand)
        {
            var target = commandIndex + 1 < args.Length && !IsOptionToken(args[commandIndex + 1]) ? args[commandIndex + 1] : null;
            return target is null ? CliParseOutcome.Help(null) : ResolveHelpForName(commands, target);
        }

        // 未知或歧义命令词 + --help 时与既有行为一致：回退总帮助（退出码 0）。
        return CliParseOutcome.Help(lookup.Command?.Name);
    }

    private static CliParseOutcome ResolveHelpForName(IReadOnlyList<CliCommandSpec> commands, string name)
    {
        var lookup = ResolveCommand(commands, name);
        if (lookup.Command is { } command)
        {
            return CliParseOutcome.Help(command.Name);
        }

        return lookup.IsAmbiguous
            ? CliParseOutcome.Fail("App.AmbiguousCommand", name, string.Join(", ", lookup.Candidates))
            : CliParseOutcome.Fail("App.UnknownCommand", name);
    }

    private static CliParseOutcome ValidateNoCommand(string[] args, IReadOnlyList<CliOptionSpec> globalOptions)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (token == "--")
            {
                break;
            }

            if (!IsOptionToken(token))
            {
                continue;
            }

            var (spec, inline) = MatchOption(token, globalOptions);
            if (spec is null)
            {
                return CliParseOutcome.Fail("Parse.UnknownOption", OptionHead(token));
            }

            if (!spec.IsFlag && inline is null)
            {
                if (i + 1 >= args.Length || IsKnownOptionToken(args[i + 1], globalOptions))
                {
                    return CliParseOutcome.Fail("Parse.MissingValue", spec.Name);
                }

                i++;
            }
        }

        return CliParseOutcome.Fail("Parse.MissingCommand");
    }

    private static int FindCommandIndex(string[] args, IReadOnlyList<CliOptionSpec> globalOptions)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (token == "--")
            {
                return i + 1 < args.Length ? i + 1 : -1;
            }

            if (!IsOptionToken(token))
            {
                return i;
            }

            if (IsHelpToken(token))
            {
                return -1;
            }

            // 前置全局带值选项：跳过它的取值词（--db=path 形式无需跳过）。
            var (spec, inline) = MatchOption(token, globalOptions);
            if (spec is { IsFlag: false } && inline is null)
            {
                i++;
            }
        }

        return -1;
    }

    private static bool IsOptionToken(string token) => token.Length > 1 && token[0] == '-';

    private static bool IsHelpToken(string token) => HelpTokens.Contains(token, StringComparer.Ordinal);

    private static bool IsKnownOptionToken(string token, IReadOnlyList<CliOptionSpec> specs) =>
        IsOptionToken(token) && MatchOption(token, specs).Spec is not null;

    private static string OptionHead(string token)
    {
        var equals = token.IndexOf('=');
        return equals > 0 ? token[..equals] : token;
    }

    private static (CliOptionSpec? Spec, string? InlineValue) MatchOption(string token, IReadOnlyList<CliOptionSpec> specs)
    {
        var head = token;
        string? inline = null;
        var equals = token.IndexOf('=');
        if (equals > 0)
        {
            head = token[..equals];
            inline = token[(equals + 1)..];
        }

        foreach (var spec in specs)
        {
            if (string.Equals(spec.Name, head, StringComparison.Ordinal) ||
                (spec.Short is not null && string.Equals(spec.Short, head, StringComparison.Ordinal)))
            {
                return (spec, inline);
            }
        }

        return (null, inline);
    }

    private static void Store(Dictionary<string, List<string?>> options, CliOptionSpec spec, string? value)
    {
        if (!options.TryGetValue(spec.Name, out var list))
        {
            list = [];
            options[spec.Name] = list;
        }
        else if (!spec.Repeatable)
        {
            list.Clear();
        }

        list.Add(value);
    }
}
