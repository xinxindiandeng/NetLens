namespace NetLens.Services.Tests;

using NetLens.Services.Values;
using Xunit;

/// <summary>取值器方案导入 / 导出自检（§26.4.8：方案 JSON + 版本校验）。</summary>
public sealed class ValueSetDocumentTests
{
    [Fact]
    public void RoundTrip_PreservesItemsAndCategories()
    {
        var document = new ValueSetDocument(
            ValueSetDocument.CurrentSchemaVersion,
            ["登录", "接口"],
            new Dictionary<string, string>(StringComparer.Ordinal) { ["token"] = "登录" },
            [
                new PacketValueItem("token", 4, 4, PacketValueKind.Integer),
                new LiteralValueItem("端口", PacketValueKind.Integer, "8080"),
                new ExpressionValueItem("大写", "upper({端口})"),
            ]);

        var restored = ValueSetDocument.FromJson(document.ToJson());

        Assert.Equal(ValueSetDocument.CurrentSchemaVersion, restored.SchemaVersion);
        Assert.Equal(["登录", "接口"], restored.Categories);
        Assert.Equal("登录", restored.ItemCategories["token"]);
        Assert.Equal(3, restored.Items.Count);
        Assert.Equal(new PacketValueItem("token", 4, 4, PacketValueKind.Integer), restored.Items[0]);
        Assert.Equal(new LiteralValueItem("端口", PacketValueKind.Integer, "8080"), restored.Items[1]);
        Assert.Equal(new ExpressionValueItem("大写", "upper({端口})"), restored.Items[2]);

        // 导入后仍可求值（分类不参与求值，值定义完整即可）
        Assert.Equal("8080 (0x1F90)", new ValueSetEvaluator(restored.Items).Evaluate("端口").Display);
    }

    [Fact]
    public void VersionMismatch_ReportsChineseReason()
    {
        var json = """
        { "schemaVersion": 99, "categories": [], "itemCategories": {}, "items": [] }
        """;

        var error = Assert.Throws<FormatException>(() => ValueSetDocument.FromJson(json));
        Assert.Contains("版本 99", error.Message, StringComparison.Ordinal);
        Assert.Contains("不一致", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MalformedJson_ReportsChineseReason()
    {
        Assert.Contains(
            "不是有效 JSON",
            Assert.Throws<FormatException>(() => ValueSetDocument.FromJson("{ 坏 json")).Message,
            StringComparison.Ordinal);

        Assert.Contains(
            "缺少 schemaVersion",
            Assert.Throws<FormatException>(() => ValueSetDocument.FromJson("""{ "items": [] }""")).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void MissingItems_ReportsChineseReason()
    {
        var json = """{ "schemaVersion": 1, "categories": [] }""";

        Assert.Contains(
            "缺少 items",
            Assert.Throws<FormatException>(() => ValueSetDocument.FromJson(json)).Message,
            StringComparison.Ordinal);
    }
}
