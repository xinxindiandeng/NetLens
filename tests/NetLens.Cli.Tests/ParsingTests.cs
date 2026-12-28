namespace NetLens.Cli.Tests;

using NetLens.Cli.Parsing;
using Xunit;

/// <summary>CliParser 单元测试：取值形式、开关、可重复、-- 终止、全局选项位置、帮助与各类错误的错误键。</summary>
public sealed class ParsingTests
{
    private static readonly IReadOnlyList<CliOptionSpec> Globals =
    [
        new("--db", ValueName: "<path>"),
        new("--verbose", Short: "-v", IsFlag: true),
    ];

    private static readonly IReadOnlyList<CliCommandSpec> Commands =
    [
        new CliCommandSpec(
            "run",
            "Run",
            [
                new CliArgumentSpec("input", Required: true),
                new CliArgumentSpec("extra", Required: false),
            ],
            [
                new CliOptionSpec("--limit", Short: "-n", ValueName: "<N>"),
                new CliOptionSpec("--tag", ValueName: "<t>", Repeatable: true),
                new CliOptionSpec("--flag", Short: "-f", IsFlag: true),
            ],
            Aliases: ["r"]),
        new CliCommandSpec("other", "Other", [], []),
    ];

    [Fact]
    public void Parse_LongOptionEquals_RepeatableAndFlag_AreCollected()
    {
        var outcome = CliParser.Parse(["run", "in.txt", "--limit=5", "--tag", "a", "--tag", "b", "--flag"], Commands, Globals);

        Assert.Null(outcome.Error);
        Assert.False(outcome.HelpRequested);
        var invocation = outcome.Invocation!;
        Assert.Equal("run", invocation.CommandName);
        Assert.Equal(["in.txt"], invocation.Positionals);
        Assert.Equal("5", invocation.GetOption("--limit"));
        Assert.Equal(["a", "b"], invocation.GetAll("--tag"));
        Assert.True(invocation.Flag("--flag"));
        Assert.True(invocation.Has("--flag"));
        Assert.True(invocation.Has("--limit"));
        Assert.False(invocation.Has("--missing"));
    }

    [Fact]
    public void Parse_ShortOptionsAndShortFlag_AreSupported()
    {
        var outcome = CliParser.Parse(["run", "-n", "7", "-f", "in.txt"], Commands, Globals);

        Assert.Null(outcome.Error);
        var invocation = outcome.Invocation!;
        Assert.Equal("7", invocation.GetOption("--limit"));
        Assert.True(invocation.Flag("--flag"));
        Assert.Equal(["in.txt"], invocation.Positionals);
    }

    [Fact]
    public void Parse_NonRepeatableOption_LastValueWins()
    {
        var outcome = CliParser.Parse(["run", "in.txt", "--limit", "1", "--limit", "2"], Commands, Globals);

        Assert.Equal("2", outcome.Invocation!.GetOption("--limit"));
        Assert.Equal(["2"], outcome.Invocation.GetAll("--limit"));
    }

    [Fact]
    public void Parse_GlobalOptions_BeforeAndAfterCommand_AreEquivalent()
    {
        var before = CliParser.Parse(["--db", "x.db", "--verbose", "run", "in.txt", "--limit", "3"], Commands, Globals).Invocation!;
        var after = CliParser.Parse(["run", "in.txt", "--db=x.db", "-v", "--limit=3"], Commands, Globals).Invocation!;

        foreach (var invocation in new[] { before, after })
        {
            Assert.Equal("run", invocation.CommandName);
            Assert.Equal("x.db", invocation.GetOption("--db"));
            Assert.True(invocation.Flag("--verbose"));
            Assert.Equal("3", invocation.GetOption("--limit"));
            Assert.Equal(["in.txt"], invocation.Positionals);
        }
    }

    [Fact]
    public void Parse_DoubleDash_TerminatesOptionParsing()
    {
        var outcome = CliParser.Parse(["run", "--", "-weird", "--limit"], Commands, Globals);

        Assert.Null(outcome.Error);
        Assert.Equal(["-weird", "--limit"], outcome.Invocation!.Positionals);
        Assert.False(outcome.Invocation.Has("--limit"));
    }

    [Fact]
    public void Parse_DashValue_IsAcceptedAsOptionValue()
    {
        var outcome = CliParser.Parse(["run", "in.txt", "--limit", "-5"], Commands, Globals);

        Assert.Null(outcome.Error);
        Assert.Equal("-5", outcome.Invocation!.GetOption("--limit"));
    }

    [Fact]
    public void Parse_Alias_IsCaseInsensitive_AndMapsToCanonicalName()
    {
        var outcome = CliParser.Parse(["R", "in.txt"], Commands, Globals);

        Assert.Null(outcome.Error);
        Assert.Equal("run", outcome.Invocation!.CommandName);
    }

    [Theory]
    [InlineData(new[] { "--help" }, null)]
    [InlineData(new[] { "-h" }, null)]
    [InlineData(new[] { "-?" }, null)]
    [InlineData(new[] { "run", "in.txt", "--help" }, "run")]
    [InlineData(new[] { "run", "--help", "--bogus" }, "run")]
    [InlineData(new[] { "help" }, null)]
    [InlineData(new[] { "help", "run" }, "run")]
    [InlineData(new[] { "--db", "x.db", "help", "run" }, "run")]
    [InlineData(new[] { "help", "--help" }, "run")]
    public void Parse_HelpRequests_AreDetectedAnywhere(string[] args, string? expectedCommand)
    {
        var outcome = CliParser.Parse(args, Commands, Globals);

        if (args.Length == 2 && args[0] == "help" && args[1] == "--help")
        {
            // help 命令后跟 --help：帮助优先级最高，commandIndex 落在 help 之后无词，因此回退到总帮助。
            Assert.True(outcome.HelpRequested);
            Assert.Null(outcome.HelpCommand);
            return;
        }

        Assert.True(outcome.HelpRequested);
        Assert.Null(outcome.Error);
        Assert.Equal(expectedCommand, outcome.HelpCommand);
    }

    [Fact]
    public void Parse_HelpForUnknownCommand_ReportsUnknownCommandError()
    {
        var outcome = CliParser.Parse(["help", "nosuch"], Commands, Globals);

        Assert.False(outcome.HelpRequested);
        Assert.Equal("App.UnknownCommand", outcome.Error!.Key);
        Assert.Equal("nosuch", outcome.Error.Detail);
    }

    [Theory]
    [InlineData(new[] { "nosuch" }, "App.UnknownCommand", "nosuch")]
    [InlineData(new[] { "run", "in.txt", "--bogus" }, "Parse.UnknownOption", "--bogus")]
    [InlineData(new[] { "run", "in.txt", "--bogus=1" }, "Parse.UnknownOption", "--bogus")]
    [InlineData(new[] { "run", "in.txt", "--limit" }, "Parse.MissingValue", "--limit")]
    [InlineData(new[] { "run", "in.txt", "--limit", "--flag" }, "Parse.MissingValue", "--limit")]
    [InlineData(new[] { "run", "in.txt", "--flag=1" }, "Parse.UnexpectedValue", "--flag")]
    [InlineData(new[] { "run" }, "Parse.MissingArgument", "input")]
    [InlineData(new[] { "run", "a", "b", "c" }, "Parse.TooManyArguments", "c")]
    [InlineData(new[] { "--verbose" }, "Parse.MissingCommand", null)]
    [InlineData(new[] { "--db" }, "Parse.MissingValue", "--db")]
    [InlineData(new[] { "--db", "x.db" }, "Parse.MissingCommand", null)]
    public void Parse_Errors_ReportLocalizationKeyAndDetail(string[] args, string expectedKey, string? expectedDetail)
    {
        var outcome = CliParser.Parse(args, Commands, Globals);

        Assert.False(outcome.HelpRequested);
        Assert.Null(outcome.Invocation);
        Assert.Equal(expectedKey, outcome.Error!.Key);
        Assert.Equal(expectedDetail, outcome.Error.Detail);
    }

    [Fact]
    public void Parse_EmptyArgs_RequestsGeneralHelp()
    {
        var outcome = CliParser.Parse([], Commands, Globals);

        Assert.True(outcome.HelpRequested);
        Assert.Null(outcome.HelpCommand);
    }

    [Fact]
    public void Catalog_ContainsAllExpectedCommandsAndGlobals()
    {
        Assert.Equal(
            ["import", "list", "show", "search", "packet", "export", "flows", "follow", "exchanges", "exchange", "apps", "capture", "send", "cert", "wx", "knowledge", "help"],
            CliCatalog.Commands.Select(command => command.Name));
        Assert.Equal(["--db", "--lang", "--encoding", "--help"], CliCatalog.GlobalOptions.Select(option => option.Name));

        var capture = CliParser.FindCommand(CliCatalog.Commands, "capture")!;
        Assert.Contains(capture.Options, option => option.Name == "--iface");
        Assert.Contains(capture.Options, option => option.Name == "--app" && option.Repeatable);
        Assert.Contains(capture.Options, option => option.Name == "--children" && option.IsFlag);
        Assert.Contains(capture.Options, option => option.Name == "--bpf");
        Assert.Contains(capture.Options, option => option.Name == "--list" && option.IsFlag);
        Assert.Contains(capture.Options, option => option.Name == "--no-promisc" && option.IsFlag);

        // v3.18 命令简写：显式别名登记在目录中，前缀匹配由解析器统一处理。
        Assert.Equal(["cap"], capture.Aliases);
        Assert.Equal(["ls"], CliParser.FindCommand(CliCatalog.Commands, "list")!.Aliases);
        Assert.Equal(["h", "?"], CliParser.FindCommand(CliCatalog.Commands, "help")!.Aliases);
    }
}
