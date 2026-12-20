namespace NetLens.Cli.Tests;

using System.Text;
using System.Text.RegularExpressions;
using NetLens.Cli.Formatting;
using NetLens.Cli.Localization;
using Xunit;

/// <summary>本地化资源、编码解析、显示宽度与表格对齐的单元测试。</summary>
public sealed partial class LocalizationAndFormattingTests
{
    [Fact]
    public void StringTables_HaveSameKeys_NonEmptyValues_AndSamePlaceholders()
    {
        var zh = CliStringTable.ZhHans;
        var en = CliStringTable.En;

        Assert.Equal(zh.Keys.OrderBy(key => key, StringComparer.Ordinal), en.Keys.OrderBy(key => key, StringComparer.Ordinal));
        foreach (var key in zh.Keys)
        {
            Assert.False(string.IsNullOrWhiteSpace(zh[key]), $"zh-Hans 文案为空：{key}");
            Assert.False(string.IsNullOrWhiteSpace(en[key]), $"en 文案为空：{key}");
            Assert.Equal(Placeholders(zh[key]), Placeholders(en[key]));
        }
    }

    [Fact]
    public void Catalog_AllLocalizationKeys_ExistInBothLanguages()
    {
        var keys = new List<string>();
        foreach (var command in CliCatalog.Commands)
        {
            keys.Add(command.SummaryKey);
            keys.AddRange(command.Arguments.Where(argument => argument.HelpKey is not null).Select(argument => argument.HelpKey!));
            keys.AddRange(command.Options.Where(option => option.HelpKey is not null).Select(option => option.HelpKey!));
        }

        keys.AddRange(CliCatalog.GlobalOptions.Select(option => option.HelpKey!));
        keys.AddRange(
        [
            "App.UnknownCommand", "App.AmbiguousCommand", "App.InvalidLanguage", "App.InvalidEncoding", "App.Cancelled", "App.Failed",
            "Parse.UnknownOption", "Parse.MissingValue", "Parse.UnexpectedValue", "Parse.MissingArgument",
            "Parse.TooManyArguments", "Parse.MissingCommand", "Output.ErrorLine", "Output.HintLine",
            "Output.UsagePrefix", "Output.HelpHint", "Help.Title", "Help.SynopsisUsage", "Help.CommandSynopsis",
            "Help.CommandHelpUsage", "Help.OptionPlaceholder", "Help.Usage", "Help.Commands", "Help.Arguments",
            "Help.AbbreviationHint", "Help.Aliases",
            "Help.Options", "Help.GlobalOptions", "Help.Examples", "Validation.IntegerOption",
            "Validation.PositiveIntegerOption", "Validation.NonNegativeIntegerOption",
            "Validation.PositiveNumberOption", "Validation.Conflict", "Validation.RangeOption",
        ]);

        foreach (var key in keys.Distinct(StringComparer.Ordinal))
        {
            Assert.True(CliStringTable.ZhHans.ContainsKey(key), $"zh-Hans 缺少资源键：{key}");
            Assert.True(CliStringTable.En.ContainsKey(key), $"en 缺少资源键：{key}");
        }
    }

    [Fact]
    public void CliText_MissingKeyFallsBackToKey_AndBadFormatReturnsTemplate()
    {
        var text = CliLanguage.Chinese.Text;

        Assert.Equal("Missing.Key", text.Get("Missing.Key"));
        Assert.Null(text.Find("Missing.Key"));

        var template = text.Get("Validation.IntegerOption");
        Assert.Equal(text.Get("Out.Show.Footer"), text.Format("Out.Show.Footer", "1"));
        Assert.Equal("--limit 需要整数。", text.Format("Validation.IntegerOption", "--limit"));
    }

    [Theory]
    [InlineData("zh", "zh-Hans")]
    [InlineData("zh-Hans", "zh-Hans")]
    [InlineData("zh-CN", "zh-Hans")]
    [InlineData("en", "en")]
    [InlineData("EN-us", "en")]
    public void CliLanguage_TryParse_AcceptsKnownNames(string value, string expectedCode)
    {
        Assert.True(CliLanguage.TryParse(value, out var language));
        Assert.Equal(expectedCode, language.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("fr")]
    [InlineData("auto")]
    public void CliLanguage_TryParse_RejectsUnknownNames(string? value)
    {
        Assert.False(CliLanguage.TryParse(value, out var language));
        Assert.Same(CliLanguage.Chinese, language);
    }

    [Fact]
    public void ResolveFromArguments_PrefersArgumentThenEnvironmentThenDefault()
    {
        Assert.Same(CliLanguage.English, CliLanguage.ResolveFromArguments(["list", "--lang", "en"], "zh"));
        Assert.Same(CliLanguage.English, CliLanguage.ResolveFromArguments(["--lang=en", "list"], null));
        Assert.Same(CliLanguage.English, CliLanguage.ResolveFromArguments(["list"], "en-US"));
        Assert.Same(CliLanguage.Chinese, CliLanguage.ResolveFromArguments(["list"], null));
        Assert.Same(CliLanguage.Chinese, CliLanguage.ResolveFromArguments(["list", "--lang", "fr"], "en"));
    }

    [Fact]
    public void Encodings_ResolveKnownNames_AndFallbackForUnknown()
    {
        Assert.True(CliEncodings.TryResolve(null, out var defaultEncoding));
        Assert.Equal(65001, defaultEncoding.CodePage);
        Assert.Empty(defaultEncoding.GetPreamble());

        Assert.True(CliEncodings.TryResolve("utf-8", out var utf8));
        Assert.Equal(65001, utf8.CodePage);
        Assert.Empty(utf8.GetPreamble());
        Assert.Equal(3, utf8.GetBytes("中").Length);

        Assert.True(CliEncodings.TryResolve("gbk", out var gbk));
        Assert.Equal(936, gbk.CodePage);
        Assert.Equal(2, gbk.GetBytes("中").Length);
        Assert.Equal("中文", gbk.GetString(gbk.GetBytes("中文")));

        Assert.True(CliEncodings.TryResolve("gb18030", out var gb18030));
        Assert.Equal(54936, gb18030.CodePage);

        Assert.True(CliEncodings.TryResolve("utf-16", out var utf16));
        Assert.Equal(1200, utf16.CodePage);
        Assert.Empty(utf16.GetPreamble());

        CliEncodings.TryResolve("gbk", out var fallback);
        Assert.True(CliEncodings.TryResolve("auto", out var auto, autoFallback: fallback));
        Assert.Equal(936, auto.CodePage);

        Assert.False(CliEncodings.TryResolve("no-such-encoding", out var invalid));
        Assert.Equal(65001, invalid.CodePage);
    }

    [Fact]
    public void TextWidth_MeasuresCjkCombiningFullWidthAndEmoji()
    {
        Assert.Equal(0, TextWidth.Measure(null));
        Assert.Equal(0, TextWidth.Measure(string.Empty));
        Assert.Equal(5, TextWidth.Measure("hello"));
        Assert.Equal(4, TextWidth.Measure("中文"));
        Assert.Equal(7, TextWidth.Measure("ID 名称"));
        Assert.Equal(2, TextWidth.Measure("："));
        Assert.Equal(1, TextWidth.Measure("e\u0301"));
        Assert.Equal(2, TextWidth.Measure("😀"));
        // 歧义宽度字符（如间隔号）按 1 列处理，与多数终端默认设置一致。
        Assert.Equal(1, TextWidth.Measure("·"));
    }

    [Fact]
    public void TextWidth_Padding_UsesDisplayColumns_AndNeverTruncates()
    {
        Assert.Equal("中文  ", TextWidth.PadRight("中文", 6));
        Assert.Equal("   12", TextWidth.PadLeft("12", 5));
        Assert.Equal("中文", TextWidth.PadRight("中文", 2));
        Assert.Equal("abcdef", TextWidth.PadLeft("abcdef", 3));
    }

    [Fact]
    public void CliTable_AlignsMixedCjkRows_ByDisplayWidth()
    {
        var table = new CliTable()
            .AddColumn("名称")
            .AddColumn("值", rightAlign: true)
            .AddRow("中文", "1")
            .AddRow("ab", "2");
        var writer = new StringWriter();

        table.Print(writer);

        var lines = writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Equal("名称 值", lines[0]);
        Assert.Equal("中文  1", lines[1]);
        Assert.Equal("ab    2", lines[2]);
    }

    [Fact]
    public void CliTable_WrongCellCount_Throws()
    {
        var table = new CliTable().AddColumn("A").AddColumn("B");

        Assert.Throws<ArgumentException>(() => table.AddRow("only-one"));
    }

    private static SortedSet<int> Placeholders(string template) =>
        [.. PlaceholderRegex().Matches(template).Select(match => int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))];

    [GeneratedRegex(@"\{(\d+)(?:[^}]*)\}")]
    private static partial Regex PlaceholderRegex();
}
