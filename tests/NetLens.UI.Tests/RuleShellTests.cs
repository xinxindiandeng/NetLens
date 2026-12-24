namespace NetLens.UI.Tests;

using NetLens.Kernel.Models;
using NetLens.Modules.Rules;
using NetLens.Services.Rules;
using NetLens.UI;
using Xunit;

/// <summary>规则面板自检（§26.4.3 / §26.4.4 / §26.4.9：空规则不可启用、条件列拼接、表单 ↔ 规则映射、试跑命中累计）。</summary>
public sealed class RuleShellTests
{
    [Fact]
    public void EmptyRule_CannotBeEnabled()
    {
        Assert.False(new RuleRow(Guid.Empty, string.Empty, ["tcp.port == 443"], "草稿").CanEnable);
        Assert.False(new RuleRow(Guid.Empty, "拦截 443", [string.Empty], "草稿").CanEnable);
        Assert.True(new RuleRow(Guid.Empty, "拦截 443", ["tcp.port == 443"], "草稿").CanEnable);
    }

    [Fact]
    public void Target_JoinsOnlyFilledFields()
    {
        var row = new RuleRow(Guid.Empty, "改 HOST", ["header:Host", "替换", "example.com"], "已保存");
        Assert.Equal("header:Host · 替换 · example.com", row.Target);

        row.Update("改 HOST", ["header:Host", string.Empty, "example.com"]);
        Assert.Equal("header:Host · example.com", row.Target);
        Assert.Equal("已保存", row.Note);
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

    [Fact]
    public void ModifierMapping_SupportsHeaderReplaceAndRemove()
    {
        Assert.True(RulePanelMapping.TryBuild(
            "modifier", Guid.Empty, "改 UA", ["header:User-Agent", "替换", "NetLens"], 100, out var replace, out var error));
        Assert.Null(error);
        Assert.Equal("rewrite-request", replace!.Actions[0].Type);
        Assert.Equal("NetLens", replace!.Actions[0].Parameters.GetProperty("headers").GetProperty("User-Agent").GetString());
        Assert.Equal("header:User-Agent · 替换 · NetLens", string.Join(" · ", RulePanelMapping.Describe("modifier", replace)));

        Assert.True(RulePanelMapping.TryBuild(
            "modifier", Guid.Empty, "删 UA", ["header:User-Agent", "删除", string.Empty], 100, out var remove, out _));
        Assert.Equal("User-Agent", remove!.Actions[0].Parameters.GetProperty("headersToRemove")[0].GetString());
        Assert.Equal("header:User-Agent · 删除", string.Join(" · ", RulePanelMapping.Describe("modifier", remove).Where(value => value.Length > 0)));
    }

    [Fact]
    public void ModifierMapping_RejectsUnsupportedTarget()
    {
        Assert.False(RulePanelMapping.TryBuild("modifier", Guid.Empty, "改", ["cookie", "替换", "x"], 100, out _, out var error));
        Assert.Contains("支持", error);
        Assert.False(RulePanelMapping.TryBuild("modifier", Guid.Empty, "改", ["url", "删除", string.Empty], 100, out _, out var deleteError));
        Assert.Contains("不支持删除", deleteError);
    }

    [Fact]
    public async Task Preview_CountsHitsPerRule()
    {
        var store = new InMemoryRuleStore();
        var rules = new RuleService(store, new BreakpointManager(), new RewriteEngine(store));
        Assert.True(RulePanelMapping.TryBuild(
            "modifier", Guid.Empty, "改 UA", ["header:User-Agent", "替换", "NetLens"], 100, out var rule, out _));
        Assert.True((await rules.ValidateAndSaveAsync(rule!, CancellationToken.None)).IsSuccess);
        Assert.True((await rules.SetEnabledAsync(rule!.Id, true, CancellationToken.None)).IsSuccess);

        var headers = new HttpHeaders();
        headers.Add("User-Agent", "curl");
        var request = new HttpRequestData("GET", "http", "example.com", "/api", string.Empty, "HTTP/1.1", headers, BodyPayload.Empty, DateTimeOffset.UnixEpoch);
        var report = await rules.PreviewAsync([new HttpExchangeContext(1, null, null, request)], CancellationToken.None);

        Assert.True(report.IsAvailable);
        Assert.Equal(1, report.Exchanges);
        Assert.Equal(1, report.MatchedExchanges);
        Assert.Equal(1, report.Mutations);
        Assert.Equal(1, rules.HitCount(rule.Id));
        Assert.Contains("header", string.Join(";", report.Summaries), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Preview_WithoutEngine_ReportsUnavailable()
    {
        var rules = new RuleService(new InMemoryRuleStore(), new BreakpointManager());
        var request = new HttpRequestData("GET", "http", "example.com", "/", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, DateTimeOffset.UnixEpoch);
        var report = await rules.PreviewAsync([new HttpExchangeContext(1, null, null, request)], CancellationToken.None);
        Assert.False(report.IsAvailable);
        Assert.Contains("重写引擎", report.UnavailableReason ?? string.Empty);
    }
}
