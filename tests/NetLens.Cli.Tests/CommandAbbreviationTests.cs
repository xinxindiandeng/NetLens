namespace NetLens.Cli.Tests;

using NetLens.Cli.Parsing;
using Xunit;

/// <summary>
/// 命令简写测试（解析层）：显式别名、无歧义前缀（同时比较规范名与别名，忽略大小写）、
/// 歧义前缀返回候选列表且不擅自替用户选择、未知词仍报未知命令、help 目标同样支持简写。
/// </summary>
public sealed class CommandAbbreviationTests
{
    [Theory]
    [InlineData("capture", "capture")]
    [InlineData("cap", "capture")]
    [InlineData("CAP", "capture")]
    [InlineData("cert", "cert")]
    [InlineData("ce", "cert")]
    [InlineData("list", "list")]
    [InlineData("ls", "list")]
    [InlineData("l", "list")]
    [InlineData("LS", "list")]
    [InlineData("sea", "search")]
    [InlineData("sen", "send")]
    [InlineData("sh", "show")]
    [InlineData("p", "packet")]
    [InlineData("i", "import")]
    [InlineData("a", "apps")]
    [InlineData("app", "apps")]
    [InlineData("fl", "flows")]
    [InlineData("fo", "follow")]
    [InlineData("exp", "export")]
    [InlineData("exchange", "exchange")]
    [InlineData("exchanges", "exchanges")]
    [InlineData("h", "help")]
    [InlineData("?", "help")]
    [InlineData("he", "help")]
    public void ResolveCommand_ExactAliasOrUniquePrefix_MapsToCatalogCommand(string token, string expectedName)
    {
        var lookup = CliParser.ResolveCommand(CliCatalog.Commands, token);

        Assert.False(lookup.IsAmbiguous);
        Assert.NotNull(lookup.Command);
        Assert.Equal(expectedName, lookup.Command!.Name);
        Assert.Empty(lookup.Candidates);
        Assert.Equal(expectedName, CliParser.FindCommand(CliCatalog.Commands, token)!.Name);
    }

    [Theory]
    [InlineData("ex", "exchange, exchanges, export")]
    [InlineData("e", "exchange, exchanges, export")]
    [InlineData("exch", "exchange, exchanges")]
    [InlineData("s", "search, send, show")]
    [InlineData("f", "flows, follow")]
    [InlineData("c", "capture, cert")]
    public void ResolveCommand_AmbiguousPrefix_ReturnsCandidatesInCatalogOrder(string token, string expectedCandidates)
    {
        var lookup = CliParser.ResolveCommand(CliCatalog.Commands, token);

        Assert.True(lookup.IsAmbiguous);
        Assert.Null(lookup.Command);
        Assert.Equal(expectedCandidates, string.Join(", ", lookup.Candidates));
        Assert.Null(CliParser.FindCommand(CliCatalog.Commands, token));
    }

    [Fact]
    public void Parse_AmbiguousPrefix_ReportsLocalizationKeyWithTokenAndCandidates()
    {
        var outcome = CliParser.Parse(["ex"], CliCatalog.Commands, CliCatalog.GlobalOptions);

        Assert.Null(outcome.Invocation);
        Assert.False(outcome.HelpRequested);
        Assert.Equal("App.AmbiguousCommand", outcome.Error!.Key);
        Assert.Equal("ex", outcome.Error.Detail);
        Assert.Equal("exchange, exchanges, export", outcome.Error.Detail2);
    }

    [Fact]
    public void Parse_UnknownOrEmptyCommand_StillReportsUnknownCommand()
    {
        var unknown = CliParser.Parse(["zzz"], CliCatalog.Commands, CliCatalog.GlobalOptions);
        Assert.Equal("App.UnknownCommand", unknown.Error!.Key);
        Assert.Equal("zzz", unknown.Error.Detail);
        Assert.Null(unknown.Error.Detail2);

        var empty = CliParser.Parse([""], CliCatalog.Commands, CliCatalog.GlobalOptions);
        Assert.Equal("App.UnknownCommand", empty.Error!.Key);
        Assert.Equal("", empty.Error.Detail);
    }

    [Fact]
    public void Parse_AbbreviatedCommand_MapsToCanonicalNameAndKeepsOptionsAndArguments()
    {
        var show = CliParser.Parse(["sh", "1", "--limit", "20"], CliCatalog.Commands, CliCatalog.GlobalOptions);
        Assert.Null(show.Error);
        Assert.Equal("show", show.Invocation!.CommandName);
        Assert.Equal(["1"], show.Invocation.Positionals);
        Assert.Equal("20", show.Invocation.GetOption("--limit"));

        var capture = CliParser.Parse(["CAP", "--list", "--app", "curl", "--children"], CliCatalog.Commands, CliCatalog.GlobalOptions);
        Assert.Null(capture.Error);
        Assert.Equal("capture", capture.Invocation!.CommandName);
        Assert.True(capture.Invocation.Flag("--list"));
        Assert.Equal(["curl"], capture.Invocation.GetAll("--app"));
        Assert.True(capture.Invocation.Flag("--children"));

        var list = CliParser.Parse(["ls", "--db", "x.db"], CliCatalog.Commands, CliCatalog.GlobalOptions);
        Assert.Equal("list", list.Invocation!.CommandName);
        Assert.Equal("x.db", list.Invocation.GetOption("--db"));
    }

    [Theory]
    [InlineData(new[] { "?" }, null)]
    [InlineData(new[] { "h" }, null)]
    [InlineData(new[] { "help", "cap" }, "capture")]
    [InlineData(new[] { "h", "ls" }, "list")]
    [InlineData(new[] { "cap", "--help" }, "capture")]
    [InlineData(new[] { "ls", "-h" }, "list")]
    [InlineData(new[] { "h", "cap", "--help" }, "capture")]
    public void Parse_AbbreviatedTokens_WorkForHelpRequests(string[] args, string? expectedHelpCommand)
    {
        var outcome = CliParser.Parse(args, CliCatalog.Commands, CliCatalog.GlobalOptions);

        Assert.True(outcome.HelpRequested);
        Assert.Null(outcome.Error);
        Assert.Equal(expectedHelpCommand, outcome.HelpCommand);
    }

    [Fact]
    public void Parse_HelpTarget_SupportsAbbreviationAndReportsAmbiguity()
    {
        var ambiguous = CliParser.Parse(["help", "ex"], CliCatalog.Commands, CliCatalog.GlobalOptions);
        Assert.Equal("App.AmbiguousCommand", ambiguous.Error!.Key);
        Assert.Equal("ex", ambiguous.Error.Detail);
        Assert.Equal("exchange, exchanges, export", ambiguous.Error.Detail2);

        var unknown = CliParser.Parse(["help", "zzz"], CliCatalog.Commands, CliCatalog.GlobalOptions);
        Assert.Equal("App.UnknownCommand", unknown.Error!.Key);
        Assert.Equal("zzz", unknown.Error.Detail);

        // 未知/歧义命令词后跟 --help：沿用既有行为回退到总帮助（退出码 0）。
        var fallback = CliParser.Parse(["ex", "--help"], CliCatalog.Commands, CliCatalog.GlobalOptions);
        Assert.True(fallback.HelpRequested);
        Assert.Null(fallback.HelpCommand);
    }
}
