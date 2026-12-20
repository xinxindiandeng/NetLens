namespace NetLens.Cli;

using NetLens.Cli.Formatting;
using NetLens.Cli.Localization;
using NetLens.Cli.Parsing;

/// <summary>帮助输出：总帮助与单命令帮助，按当前语言与显示宽度对齐。</summary>
public static class CliHelpPrinter
{
    /// <summary>输出帮助；<paramref name="commandName"/> 为 <c>null</c> 时输出总帮助。</summary>
    public static void Print(CliContext ctx, string? commandName)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (commandName is null)
        {
            PrintGeneral(ctx);
            return;
        }

        var command = CliParser.FindCommand(CliCatalog.Commands, commandName);
        if (command is null)
        {
            PrintGeneral(ctx);
            return;
        }

        PrintCommand(ctx, command);
    }

    /// <summary>输出总帮助。</summary>
    public static void PrintGeneral(CliContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var writer = ctx.Output;
        writer.WriteLine(ctx.T("Help.Title"));
        writer.WriteLine();

        writer.WriteLine(ctx.T("Help.Usage"));
        writer.WriteLine(ctx.F("Help.SynopsisUsage", ctx.T("Help.OptionPlaceholder")));
        writer.WriteLine(ctx.T("Help.CommandHelpUsage"));
        writer.WriteLine();

        writer.WriteLine(ctx.T("Help.Commands"));
        var commands = CliCatalog.Commands
            .Select(command => (Label: CommandLabel(command), Text: ctx.T(command.SummaryKey)))
            .ToList();
        WriteAlignedItems(writer, commands);
        writer.WriteLine("  " + ctx.T("Help.AbbreviationHint"));
        writer.WriteLine();

        writer.WriteLine(ctx.T("Help.GlobalOptions"));
        WriteAlignedItems(writer, [.. CliCatalog.GlobalOptions.Select(option => (OptionLabel(option), ctx.T(option.HelpKey ?? option.Name)))]);
        writer.WriteLine();

        writer.WriteLine(ctx.T("Help.Examples"));
        foreach (var example in CliCatalog.Examples)
        {
            writer.WriteLine("  " + example);
        }
    }

    /// <summary>输出单个命令的用法、说明、参数、选项、全局选项与示例。</summary>
    public static void PrintCommand(CliContext ctx, CliCommandSpec command)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(command);
        var writer = ctx.Output;

        writer.WriteLine(ctx.T("Help.Usage"));
        writer.WriteLine(CommandSynopsis(ctx, command));
        writer.WriteLine();
        writer.WriteLine(ctx.T(command.SummaryKey));
        if (command.Aliases is { Count: > 0 } aliases)
        {
            writer.WriteLine(ctx.F("Help.Aliases", string.Join(", ", aliases)));
        }

        if (command.Arguments.Count > 0)
        {
            writer.WriteLine();
            writer.WriteLine(ctx.T("Help.Arguments"));
            WriteAlignedItems(writer, [.. command.Arguments.Select(argument => (ArgumentLabel(argument), argument.HelpKey is { } key ? ctx.T(key) : string.Empty))]);
        }

        if (command.Options.Count > 0)
        {
            writer.WriteLine();
            writer.WriteLine(ctx.T("Help.Options"));
            WriteAlignedItems(writer, [.. command.Options.Select(option => (OptionLabel(option), option.HelpKey is { } key ? ctx.T(key) : string.Empty))]);
        }

        writer.WriteLine();
        writer.WriteLine(ctx.T("Help.GlobalOptions"));
        WriteAlignedItems(writer, [.. CliCatalog.GlobalOptions.Select(option => (OptionLabel(option), option.HelpKey is { } key ? ctx.T(key) : string.Empty))]);

        if (command.Examples is { Count: > 0 } examples)
        {
            writer.WriteLine();
            writer.WriteLine(ctx.T("Help.Examples"));
            foreach (var example in examples)
            {
                writer.WriteLine("  " + example);
            }
        }
    }

    private static string CommandSynopsis(CliContext ctx, CliCommandSpec command)
    {
        var parts = new List<string> { command.Name };
        foreach (var argument in command.Arguments)
        {
            parts.Add(argument.Required ? $"<{argument.Name}>" : $"[<{argument.Name}>]");
        }

        if (command.Options.Count > 0 || CliCatalog.GlobalOptions.Count > 0)
        {
            parts.Add(ctx.T("Help.OptionPlaceholder"));
        }

        return ctx.F("Help.CommandSynopsis", string.Join(' ', parts));
    }

    private static void WriteAlignedItems(TextWriter writer, List<(string Label, string Text)> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        var width = items.Max(item => TextWidth.Measure(item.Label)) + 2;
        foreach (var (label, text) in items)
        {
            writer.WriteLine("  " + TextWidth.PadRight(label, width) + text);
        }
    }

    /// <summary>命令标签：规范名 + 括号内显式别名（如 <c>capture (cap)</c>），无别名时只显示规范名。</summary>
    private static string CommandLabel(CliCommandSpec command) =>
        command.Aliases is { Count: > 0 } aliases ? $"{command.Name} ({string.Join(", ", aliases)})" : command.Name;

    private static string ArgumentLabel(CliArgumentSpec argument) =>
        argument.Required ? $"<{argument.Name}>" : $"[<{argument.Name}>]";

    private static string OptionLabel(CliOptionSpec option)
    {
        var name = option.Short is null ? option.Name : $"{option.Short}, {option.Name}";
        return option.IsFlag ? name : $"{name} {option.ValueName ?? "<value>"}";
    }
}
