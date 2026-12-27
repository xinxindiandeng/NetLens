namespace NetLens.UI.Tests;

using NetLens.Application.Common;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Services.Ai;
using NetLens.UI;
using Xunit;

/// <summary>AI 分析面板视图模型测试（F109 / F86）：事件订阅入列、未装配与无选中提示、过滤建议按钮写结果。</summary>
public sealed class AnalysisInsightPanelViewModelTests
{
    [Fact]
    public async Task ViewModel_WithoutServices_RefusesInputsWithChineseStatus()
    {
        var vm = new AnalysisInsightPanelViewModel(null, null);

        Assert.Empty(vm.Insights);
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);

        await vm.RunAnalysisAsync(1);
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);

        await vm.ExplainPacketAsync(1);
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);

        await vm.SuggestFilterAsync();
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExplainPacket_WithoutSelection_AsksForPacket()
    {
        var ai = new AiAssistUseCase(new AiService(new AssistantEngine(new OfflineEngine())), new UseCaseRunner());
        var vm = new AnalysisInsightPanelViewModel(null, ai);

        await vm.ExplainPacketAsync(null);

        Assert.Contains("选中一条封包", vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Insights_AreFilledByEventBus_NewestFirst()
    {
        var bus = new TypedAppEventBus();
        var vm = new AnalysisInsightPanelViewModel(null, null, bus);

        await bus.PublishAsync(new AnalysisInsightStreamed(1, Insight("i-1", "第一条")), TestContext.Current.CancellationToken);
        await bus.PublishAsync(new AnalysisInsightStreamed(2, Insight("i-2", "第二条")), TestContext.Current.CancellationToken);

        Assert.Equal(2, vm.Insights.Count);
        Assert.Equal("i-2", vm.Insights[0].Id);

        vm.Dispose();
        await bus.PublishAsync(new AnalysisInsightStreamed(3, Insight("i-3", "释放后不再收")), TestContext.Current.CancellationToken);
        Assert.Equal(2, vm.Insights.Count);
    }

    [Fact]
    public async Task SuggestFilter_WritesDeterministicExpression()
    {
        var ai = new AiAssistUseCase(new AiService(new AssistantEngine(new OfflineEngine())), new UseCaseRunner());
        var vm = new AnalysisInsightPanelViewModel(null, ai) { FilterRequest = "只看 5xx 的 HTTP 响应" };

        await vm.SuggestFilterAsync();

        Assert.StartsWith("http.response.code >= 500", vm.SuggestionText, StringComparison.Ordinal);
        Assert.Contains("确定性映射", vm.SuggestionText, StringComparison.Ordinal);
    }

    private static AnalysisInsight Insight(string id, string title) => new(
        id,
        AnalysisKind.General,
        InsightSeverity.Medium,
        title,
        "摘要",
        null,
        null,
        [],
        0.7,
        [],
        null,
        AnalysisRunKind.Heuristic,
        null,
        DateTimeOffset.UnixEpoch);

    /// <summary>离线引擎桩：一律返回非模型回答，让服务走确定性映射。</summary>
    private sealed class OfflineEngine : IAiEngine
    {
        public Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct) =>
            Task.FromResult(new AiAnswer(string.Empty, FromAi: false));
    }
}
