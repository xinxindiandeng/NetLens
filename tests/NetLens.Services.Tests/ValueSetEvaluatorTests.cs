namespace NetLens.Services.Tests;

using NetLens.Services.Values;
using Xunit;

/// <summary>值集求值自检（§26.4.8：简单值 / 从封包取值 / 白名单表达式 / 循环引用 / 步数上限）。</summary>
public sealed class ValueSetEvaluatorTests
{
    [Fact]
    public void Literal_ParsesByKind()
    {
        var items = new ValueItem[]
        {
            new LiteralValueItem("整数", PacketValueKind.Integer, "42"),
            new LiteralValueItem("浮点", PacketValueKind.Float, "1.5"),
            new LiteralValueItem("Hex", PacketValueKind.ByteArray, "de ad be ef"),
            new LiteralValueItem("文本", PacketValueKind.Text, "Hi 抓包"),
        };
        var evaluator = new ValueSetEvaluator(items);

        Assert.Equal("42 (0x2A)", evaluator.Evaluate("整数").Display);
        Assert.Equal("42", evaluator.Evaluate("整数").CopyText);
        Assert.Equal("1.5", evaluator.Evaluate("浮点").CopyText);
        Assert.Equal("DE AD BE EF", evaluator.Evaluate("Hex").CopyText);
        Assert.Equal("Hi 抓包", evaluator.Evaluate("文本").CopyText);
    }

    [Fact]
    public void Literal_InvalidContent_ReportsChineseReason()
    {
        var integer = new ValueSetEvaluator([new LiteralValueItem("a", PacketValueKind.Integer, "abc")]);
        Assert.Contains(
            "不能按整数解析",
            Assert.Throws<FormatException>(() => integer.Evaluate("a")).Message,
            StringComparison.Ordinal);

        var number = new ValueSetEvaluator([new LiteralValueItem("b", PacketValueKind.Float, "x1")]);
        Assert.Contains(
            "不能按浮点解析",
            Assert.Throws<FormatException>(() => number.Evaluate("b")).Message,
            StringComparison.Ordinal);

        var hex = new ValueSetEvaluator([new LiteralValueItem("c", PacketValueKind.ByteArray, "zz")]);
        Assert.Contains(
            "不能按 Hex 解析",
            Assert.Throws<FormatException>(() => hex.Evaluate("c")).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Expression_WhitelistFunctions_AndNesting()
    {
        var items = new ValueItem[]
        {
            new LiteralValueItem("载荷", PacketValueKind.Text, "Hello"),
            new ExpressionValueItem("小写", "lower({载荷})"),
            new ExpressionValueItem("长度", "len({载荷})"),
            new ExpressionValueItem("前两位", "sub({载荷},0,2)"),
            new ExpressionValueItem("嵌套", "upper(sub({载荷},1,3))"),
            new ExpressionValueItem("拼接", "concat({载荷}, \"-\", 7)"),
            new ExpressionValueItem("替换", "replace({载荷}, \"l\", \"L\")"),
            new ExpressionValueItem("Hex", "hex(\"Hi\")"),
            new ExpressionValueItem("回文本", "num(\"4869\")"),
        };
        var evaluator = new ValueSetEvaluator(items);

        Assert.Equal("hello", evaluator.Evaluate("小写").CopyText);
        Assert.Equal("5", evaluator.Evaluate("长度").CopyText);
        Assert.Equal("He", evaluator.Evaluate("前两位").CopyText);
        Assert.Equal("ELL", evaluator.Evaluate("嵌套").CopyText);
        Assert.Equal("Hello-7", evaluator.Evaluate("拼接").CopyText);
        Assert.Equal("HeLLo", evaluator.Evaluate("替换").CopyText);
        Assert.Equal("4869", evaluator.Evaluate("Hex").CopyText);
        Assert.Equal("Hi", evaluator.Evaluate("回文本").CopyText);
    }

    [Fact]
    public void Expression_ReferencesPacketAndOtherValues()
    {
        var items = new ValueItem[]
        {
            new PacketValueItem("头部", 0, 2, PacketValueKind.ByteArray),
            new ExpressionValueItem("大写", "upper({头部})"),
        };
        var evaluator = new ValueSetEvaluator(items, [0xDE, 0xAD, 0xBE]);

        Assert.Equal("DE AD", evaluator.Evaluate("头部").CopyText);
        Assert.Equal("DE AD", evaluator.Evaluate("大写").CopyText);
    }

    [Fact]
    public void Expression_Errors_AreChinese()
    {
        var unknown = new ValueSetEvaluator([new ExpressionValueItem("a", "foo(1)")]);
        Assert.Contains("未知函数", Assert.Throws<FormatException>(() => unknown.Evaluate("a")).Message, StringComparison.Ordinal);

        var args = new ValueSetEvaluator([new ExpressionValueItem("b", "lower()")]);
        Assert.Contains("需要 1 个参数", Assert.Throws<FormatException>(() => args.Evaluate("b")).Message, StringComparison.Ordinal);

        var bracket = new ValueSetEvaluator([new ExpressionValueItem("c", "lower(\"x\"")]);
        Assert.Contains("缺少右括号", Assert.Throws<FormatException>(() => bracket.Evaluate("c")).Message, StringComparison.Ordinal);

        var missing = new ValueSetEvaluator([new ExpressionValueItem("d", "lower({没有})")]);
        Assert.Contains("未定义的值", Assert.Throws<FormatException>(() => missing.Evaluate("d")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CircularReference_ReportsPath_AndOtherValuesStillWork()
    {
        var items = new ValueItem[]
        {
            new LiteralValueItem("正常", PacketValueKind.Text, "ok"),
            new ExpressionValueItem("甲", "{乙}"),
            new ExpressionValueItem("乙", "lower({甲})"),
        };
        var evaluator = new ValueSetEvaluator(items);

        var ex = Assert.Throws<FormatException>(() => evaluator.Evaluate("甲"));
        Assert.Contains("循环引用", ex.Message, StringComparison.Ordinal);
        Assert.Contains("甲", ex.Message, StringComparison.Ordinal);
        Assert.Contains("→", ex.Message, StringComparison.Ordinal);
        Assert.Equal("ok", evaluator.Evaluate("正常").CopyText);
    }

    [Fact]
    public void Expression_TooDeeplyNested_Aborts()
    {
        var expression = "lower(\"x\")";
        for (var index = 0; index < 40; index++)
        {
            expression = $"lower({expression})";
        }

        var evaluator = new ValueSetEvaluator([new ExpressionValueItem("深", expression)]);

        var ex = Assert.Throws<FormatException>(() => evaluator.Evaluate("深"));
        Assert.Contains("嵌套过深", ex.Message, StringComparison.Ordinal);
    }
}
