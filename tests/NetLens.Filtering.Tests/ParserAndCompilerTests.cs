namespace NetLens.Filtering.Tests;

using NetLens.Modules.Filtering;
using Xunit;

public sealed class ParserAndCompilerTests
{
    [Fact]
    public void Parser_RespectsPrecedence_AndBeforeOr()
    {
        var parser = new DisplayFilterParser();
        var expression = parser.Parse("a == 1 || b == 2 && c == 3");

        var or = Assert.IsType<OrExpr>(expression);
        var left = Assert.IsType<CompareExpr>(or.Left);
        Assert.Equal("a", left.Field);
        var right = Assert.IsType<AndExpr>(or.Right);
        Assert.Equal("b", Assert.IsType<CompareExpr>(right.Left).Field);
        Assert.Equal("c", Assert.IsType<CompareExpr>(right.Right).Field);
    }

    [Fact]
    public void Parser_NotAndParentheses()
    {
        var parser = new DisplayFilterParser();
        var expression = parser.Parse("not (http || dns)");

        var not = Assert.IsType<NotExpr>(expression);
        var or = Assert.IsType<OrExpr>(not.Operand);
        Assert.Equal("http", Assert.IsType<CompareExpr>(or.Left).Field);
        Assert.Equal("dns", Assert.IsType<CompareExpr>(or.Right).Field);
    }

    [Fact]
    public void Parser_SupportsSetsAndBareFields()
    {
        var parser = new DisplayFilterParser();
        var set = Assert.IsType<SetExpr>(parser.Parse("tcp.port in {80, 443}"));
        Assert.Equal(SetOperator.In, set.Op);
        Assert.Equal(2, set.Values.Count);
        Assert.Equal(80, set.Values[0].Number);

        var notIn = Assert.IsType<SetExpr>(parser.Parse("udp.port not in {53}"));
        Assert.Equal(SetOperator.NotIn, notIn.Op);

        var and = Assert.IsType<AndExpr>(parser.Parse("http && dns"));
        var left = Assert.IsType<CompareExpr>(and.Left);
        Assert.Equal(FilterValueKind.Boolean, left.Value.Kind);
        Assert.True(left.Value.Boolean);
    }

    [Fact]
    public void Parser_ReportsErrorPosition_ForIncompleteExpression()
    {
        var parser = new DisplayFilterParser();
        Assert.False(parser.TryParse("tcp.port ==", out _, out var error));
        Assert.NotNull(error);
        Assert.Equal("filter.syntax", error!.Code);
        Assert.True(error.Position >= 0);
    }

    [Fact]
    public void Lexer_HandlesEscapedStringAndIpLiteral()
    {
        var tokens = new DisplayFilterLexer("http.host == \"a\\\"b\" && ip.src == 10.0.0.1").Tokenize();
        Assert.Contains(tokens, token => token.Kind == FilterTokenKind.String && token.Text == "a\"b");
        Assert.Contains(tokens, token => token.Kind == FilterTokenKind.IpAddress && token.Text == "10.0.0.1");
        Assert.Contains(tokens, token => token.Kind == FilterTokenKind.And);
    }

    [Fact]
    public void Compiler_RejectsEmptyUnknownFieldAndBadRegex()
    {
        var compiler = new FilterCompiler(FilteringModule.CreateDefaultFieldRegistry());

        Assert.Equal("filter.empty", compiler.Compile("   ").Error!.Code);
        Assert.Equal("filter.unknown_field", compiler.Compile("nope.field == 1").Error!.Code);
        Assert.Equal("filter.regex", compiler.Compile("http.request.uri matches \"([\"").Error!.Code);
    }

    [Fact]
    public void Compiler_CachesCompiledFilters_AndTracksReferencedFields()
    {
        var compiler = new FilterCompiler(FilteringModule.CreateDefaultFieldRegistry());
        var first = compiler.Compile("tcp.port == 80 && http.request.method == \"GET\"");
        var second = compiler.Compile("tcp.port == 80 && http.request.method == \"GET\"");

        Assert.True(first.IsSuccess);
        Assert.Same(first.Filter, second.Filter);
        Assert.Contains("tcp.port", first.Filter!.ReferencedFields);
        Assert.Contains("http.request.method", first.Filter.ReferencedFields);
    }
}
