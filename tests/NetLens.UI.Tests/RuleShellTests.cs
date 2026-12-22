namespace NetLens.UI.Tests;

using NetLens.UI;
using Xunit;

/// <summary>规则壳自检（§26.4.3 / §26.4.9：空规则不可启用、条件列拼接）。</summary>
public sealed class RuleShellTests
{
    [Fact]
    public void EmptyRule_CannotBeEnabled()
    {
        Assert.False(new RuleRow(string.Empty, ["tcp.port == 443"], "空规则").CanEnable);
        Assert.False(new RuleRow("拦截 443", [string.Empty], "空规则").CanEnable);
        Assert.True(new RuleRow("拦截 443", ["tcp.port == 443"], "已保存").CanEnable);
    }

    [Fact]
    public void Target_JoinsOnlyFilledFields()
    {
        var row = new RuleRow("改 HOST", ["http.host", "替换", "example.com"], "已保存");
        Assert.Equal("http.host · 替换 · example.com", row.Target);

        row.Update("改 HOST", ["http.host", string.Empty, "example.com"]);
        Assert.Equal("http.host · example.com", row.Target);
        Assert.Equal("本地草稿 · 未接线", row.Note);
    }

    [Fact]
    public void SpecCatalog_CoversFourRulePanels()
    {
        foreach (var id in new[] { "intercept", "modifier", "responder", "redirect" })
        {
            var spec = RuleShellSpec.For(id);
            Assert.NotNull(spec);
            Assert.NotEmpty(spec.Adds);
            Assert.NotEmpty(spec.Fields);
            Assert.NotEmpty(spec.Pending);
        }

        Assert.Null(RuleShellSpec.For("home"));
    }
}
