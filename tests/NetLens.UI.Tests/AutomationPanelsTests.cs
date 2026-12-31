namespace NetLens.UI.Tests;

using System.Net;
using System.Net.Http;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Modules.Automation;
using NetLens.Services.Automation;
using NetLens.UI;
using Xunit;

/// <summary>WebHook / 转发器面板视图模型自检：地址与预算校验、启停、测试、规则增删启停排序、批量勾选、导入导出、恢复内置与未装配降级。</summary>
public sealed class AutomationPanelsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WebHookViewModel_ValidatesStartsTestsRulesAndRestores()
    {
        using var dir = new TempDirectory();
        var log = new RingBufferLogSink(128, LogLevel.Debug);
        var gate = new AutomationGate();
        using var http = new HttpClient(new StubHttpHandler());
        using var webHook = new WebHookDispatcher(SystemClock.Instance, log, gate, new AutomationBudget(clock: SystemClock.Instance), http);
        var forwarder = new ForwarderDispatcher(SystemClock.Instance, log, gate, http);
        var service = new AutomationService(gate, webHook, forwarder, new InMemoryAutomationRuleStore(), log, Path.Combine(dir.Path, "config", "automation.json"));
        var vm = new WebHookViewModel(service);

        await vm.RefreshAsync();
        Assert.Equal(2, vm.Rules.Count);
        Assert.False(vm.CanStart);
        Assert.Contains("未启动", vm.StateText, StringComparison.Ordinal);
        Assert.Contains("内置规则", vm.OwnerText, StringComparison.Ordinal);
        Assert.Contains("2 条规则", vm.RulesSummary, StringComparison.Ordinal);

        await vm.StartAsync();
        Assert.Contains("失败", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains("接口地址", vm.StatusText, StringComparison.Ordinal);

        vm.TargetUrl = "ftp://bad";
        await vm.StartAsync();
        Assert.Contains("失败", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains("http", vm.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.True(vm.CanStart);

        vm.TargetUrl = "https://example.com/hook";
        await vm.StartAsync();
        Assert.Contains("已启动", vm.StatusText, StringComparison.Ordinal);
        Assert.True(vm.IsRunning);
        Assert.False(vm.CanStart);
        Assert.True(vm.CanStop);
        Assert.Contains("运行中", vm.StateText, StringComparison.Ordinal);
        Assert.Contains("WebHook", vm.OwnerText, StringComparison.Ordinal);
        Assert.Contains("成功 0", vm.StatsText, StringComparison.Ordinal);

        await vm.TestAsync();
        Assert.Contains("成功", vm.TestOutput, StringComparison.Ordinal);
        Assert.Contains("测试回调成功", vm.StatusText, StringComparison.Ordinal);

        // F74 决策测试：桩返回 {"ok":true} 无法识别 decision → 回落内置规则并展示原因。
        await vm.TestDecisionAsync();
        Assert.Contains("回落内置规则", vm.TestOutput, StringComparison.Ordinal);
        Assert.Contains("决策测试回落内置规则", vm.StatusText, StringComparison.Ordinal);

        vm.RuleName = "自定义规则";
        vm.RuleMatch = "http.request.method == GET";
        await vm.AddRuleAsync();
        Assert.Equal(3, vm.Rules.Count);
        Assert.NotNull(vm.SelectedRule);
        Assert.Contains("已新增规则", vm.StatusText, StringComparison.Ordinal);

        await vm.ToggleRuleAsync();
        Assert.False(vm.SelectedRule!.Enabled);
        Assert.Contains("停用", vm.StatusText, StringComparison.Ordinal);

        var movedId = vm.SelectedRule!.Id;
        await vm.MoveRuleAsync(-1);
        Assert.Contains("上移", vm.StatusText, StringComparison.Ordinal);
        Assert.Equal(2, vm.Rules.Single(rule => rule.Id == movedId).Order);

        await vm.RemoveRuleAsync();
        Assert.Equal(2, vm.Rules.Count);
        Assert.Null(vm.SelectedRule);
        Assert.Contains("已删除", vm.StatusText, StringComparison.Ordinal);

        await vm.ToggleRuleAsync();
        Assert.Contains("请先选中", vm.StatusText, StringComparison.Ordinal);

        await vm.TakeOverAsync();
        Assert.Contains("已由 WebHook 接管", vm.StatusText, StringComparison.Ordinal);

        await vm.RestoreBuiltInAsync();
        Assert.False(vm.IsRunning);
        Assert.Contains("内置规则", vm.OwnerText, StringComparison.Ordinal);
        Assert.Equal(2, vm.Rules.Count);
        Assert.Contains("已恢复内置规则", vm.StatusText, StringComparison.Ordinal);

        await vm.RestoreDefaultRulesAsync();
        Assert.Contains("已恢复 WebHook 默认规则", vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ForwarderViewModel_ValidatesBudgetStartsRulesBatchAndImportExport()
    {
        using var dir = new TempDirectory();
        var log = new RingBufferLogSink(128, LogLevel.Debug);
        var gate = new AutomationGate();
        using var http = new HttpClient(new StubHttpHandler());
        using var webHook = new WebHookDispatcher(SystemClock.Instance, log, gate, new AutomationBudget(clock: SystemClock.Instance), http);
        var forwarder = new ForwarderDispatcher(SystemClock.Instance, log, gate, http);
        var service = new AutomationService(gate, webHook, forwarder, new InMemoryAutomationRuleStore(), log, Path.Combine(dir.Path, "config", "automation.json"));
        var vm = new ForwarderViewModel(service);

        await vm.RefreshAsync();
        Assert.Equal(2, vm.Rules.Count);
        Assert.Equal("4", vm.ConcurrencyText);
        Assert.Equal("10000", vm.QueueCapacityText);
        Assert.False(vm.CanStart);

        vm.TargetUrl = "https://example.com/fwd";
        vm.ConcurrencyText = "17";
        await vm.StartAsync();
        Assert.Contains("失败", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains("并发数", vm.StatusText, StringComparison.Ordinal);

        vm.ConcurrencyText = "2";
        vm.QueueCapacityText = "100001";
        await vm.SaveSettingsAsync();
        Assert.Contains("失败", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains("队列上限", vm.StatusText, StringComparison.Ordinal);

        vm.QueueCapacityText = "10";
        await vm.SaveSettingsAsync();
        Assert.Contains("已保存", vm.StatusText, StringComparison.Ordinal);
        Assert.Equal(2, service.Settings.ForwarderConcurrency);
        Assert.Equal(10, service.Settings.ForwarderQueueCapacity);

        await vm.StartAsync();
        Assert.Contains("已启动", vm.StatusText, StringComparison.Ordinal);
        Assert.True(vm.IsRunning);
        Assert.True(vm.CanStop);
        Assert.Contains("转发器", vm.OwnerText, StringComparison.Ordinal);
        Assert.Contains("队列 0", vm.StatsText, StringComparison.Ordinal);
        Assert.Contains("丢弃 0", vm.DroppedText, StringComparison.Ordinal);

        await vm.TestAsync();
        Assert.Contains("成功", vm.TestOutput, StringComparison.Ordinal);
        Assert.Contains("测试转发成功", vm.StatusText, StringComparison.Ordinal);

        vm.RuleName = "批量规则";
        vm.RuleMatch = "tls";
        await vm.AddRuleAsync();
        Assert.Equal(3, vm.Rules.Count);

        var firstId = vm.Rules[0].Id;
        vm.ToggleCheck(firstId);
        Assert.True(vm.IsChecked(firstId));
        vm.AllSelected = true;
        Assert.All(vm.Rules, rule => Assert.True(vm.IsChecked(rule.Id)));
        Assert.Contains("勾选 3", vm.RulesSummary, StringComparison.Ordinal);

        await vm.SetCheckedEnabledAsync(false);
        Assert.All(vm.Rules, rule => Assert.False(rule.Enabled));
        Assert.Contains("已停用 2 条", vm.StatusText, StringComparison.Ordinal);

        vm.AllSelected = false;
        await vm.SetCheckedEnabledAsync(true);
        Assert.Contains("请先勾选", vm.StatusText, StringComparison.Ordinal);

        vm.AllSelected = true;
        await vm.RemoveCheckedAsync();
        Assert.Empty(vm.Rules);
        Assert.Contains("已删除 3 条", vm.StatusText, StringComparison.Ordinal);

        await vm.RestoreDefaultRulesAsync();
        Assert.Equal(2, vm.Rules.Count);
        Assert.Contains("已恢复转发器默认规则", vm.StatusText, StringComparison.Ordinal);

        await vm.ExportRulesAsync();
        Assert.Contains("全部 HTTP 事务", vm.RulesJson, StringComparison.Ordinal);
        Assert.Contains("已导出 2 条", vm.StatusText, StringComparison.Ordinal);

        await vm.ImportRulesAsync();
        Assert.Equal(4, vm.Rules.Count);
        Assert.Contains("已导入 2 条", vm.StatusText, StringComparison.Ordinal);

        vm.RulesJson = "{not-array";
        await vm.ImportRulesAsync();
        Assert.Contains("失败", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains("JSON", vm.StatusText, StringComparison.Ordinal);

        await vm.MoveRuleAsync(1);
        Assert.Contains("请先选中", vm.StatusText, StringComparison.Ordinal);

        vm.SelectRule(vm.Rules[0]);
        await vm.MoveRuleAsync(-1);
        Assert.Contains("边界", vm.StatusText, StringComparison.Ordinal);
        await vm.MoveRuleAsync(1);
        Assert.Contains("下移", vm.StatusText, StringComparison.Ordinal);
        await vm.ToggleRuleAsync();
        Assert.Contains("已", vm.StatusText, StringComparison.Ordinal);
        await vm.RemoveRuleAsync();
        Assert.Equal(3, vm.Rules.Count);

        await vm.StopAsync();
        Assert.False(vm.IsRunning);
        Assert.Contains("已停止", vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ViewModels_WithoutService_ReportNotWired()
    {
        var webHook = new WebHookViewModel(null);
        Assert.Contains("未装配", webHook.StatusText, StringComparison.Ordinal);
        await webHook.RefreshAsync();
        Assert.Contains("未装配", webHook.StatusText, StringComparison.Ordinal);
        await webHook.StartAsync();
        Assert.Contains("未装配", webHook.StatusText, StringComparison.Ordinal);
        await webHook.StopAsync();
        Assert.Contains("未装配", webHook.StatusText, StringComparison.Ordinal);
        await webHook.TestAsync();
        Assert.Contains("未装配", webHook.StatusText, StringComparison.Ordinal);
        await webHook.TakeOverAsync();
        Assert.Contains("未装配", webHook.StatusText, StringComparison.Ordinal);
        await webHook.RestoreBuiltInAsync();
        Assert.Contains("未装配", webHook.StatusText, StringComparison.Ordinal);
        await webHook.AddRuleAsync();
        Assert.Contains("未装配", webHook.StatusText, StringComparison.Ordinal);
        await webHook.ToggleRuleAsync();
        Assert.Contains("未装配", webHook.StatusText, StringComparison.Ordinal);
        await webHook.MoveRuleAsync(1);
        Assert.Contains("未装配", webHook.StatusText, StringComparison.Ordinal);
        await webHook.RemoveRuleAsync();
        Assert.Contains("未装配", webHook.StatusText, StringComparison.Ordinal);
        await webHook.RestoreDefaultRulesAsync();
        Assert.Contains("未装配", webHook.StatusText, StringComparison.Ordinal);
        Assert.Contains("HOK-2001", webHook.HelpText, StringComparison.Ordinal);

        var forwarder = new ForwarderViewModel(null);
        Assert.Contains("未装配", forwarder.StatusText, StringComparison.Ordinal);
        await forwarder.RefreshAsync();
        Assert.Contains("未装配", forwarder.StatusText, StringComparison.Ordinal);
        await forwarder.StartAsync();
        Assert.Contains("未装配", forwarder.StatusText, StringComparison.Ordinal);
        await forwarder.StopAsync();
        Assert.Contains("未装配", forwarder.StatusText, StringComparison.Ordinal);
        await forwarder.TestAsync();
        Assert.Contains("未装配", forwarder.StatusText, StringComparison.Ordinal);
        await forwarder.SaveSettingsAsync();
        Assert.Contains("未装配", forwarder.StatusText, StringComparison.Ordinal);
        await forwarder.AddRuleAsync();
        Assert.Contains("未装配", forwarder.StatusText, StringComparison.Ordinal);
        await forwarder.ToggleRuleAsync();
        Assert.Contains("未装配", forwarder.StatusText, StringComparison.Ordinal);
        await forwarder.MoveRuleAsync(-1);
        Assert.Contains("未装配", forwarder.StatusText, StringComparison.Ordinal);
        await forwarder.RemoveRuleAsync();
        Assert.Contains("未装配", forwarder.StatusText, StringComparison.Ordinal);
        await forwarder.SetCheckedEnabledAsync(true);
        Assert.Contains("未装配", forwarder.StatusText, StringComparison.Ordinal);
        await forwarder.RemoveCheckedAsync();
        Assert.Contains("未装配", forwarder.StatusText, StringComparison.Ordinal);
        await forwarder.ExportRulesAsync();
        Assert.Contains("未装配", forwarder.StatusText, StringComparison.Ordinal);
        await forwarder.ImportRulesAsync();
        Assert.Contains("未装配", forwarder.StatusText, StringComparison.Ordinal);
        await forwarder.RestoreDefaultRulesAsync();
        Assert.Contains("未装配", forwarder.StatusText, StringComparison.Ordinal);
        Assert.Contains("FWD-2003", forwarder.HelpText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WebHookViewModel_TestDecision_ShowsDenyAndAllow()
    {
        using var dir = new TempDirectory();
        var log = new RingBufferLogSink(128, LogLevel.Debug);
        var gate = new AutomationGate();
        var stub = new StubHttpHandler { Body = "{\"decision\":\"deny\",\"reason\":\"面板拒绝\"}" };
        using var http = new HttpClient(stub);
        using var webHook = new WebHookDispatcher(SystemClock.Instance, log, gate, new AutomationBudget(clock: SystemClock.Instance), http);
        var forwarder = new ForwarderDispatcher(SystemClock.Instance, log, gate, http);
        var service = new AutomationService(gate, webHook, forwarder, new InMemoryAutomationRuleStore(), log, Path.Combine(dir.Path, "config", "automation.json"));
        var vm = new WebHookViewModel(service);
        vm.TargetUrl = "https://example.com/hook";
        await vm.StartAsync();

        await vm.TestDecisionAsync();
        Assert.Contains("拒绝", vm.TestOutput, StringComparison.Ordinal);
        Assert.Contains("面板拒绝", vm.TestOutput, StringComparison.Ordinal);
        Assert.Contains("决策测试命中：拒绝", vm.StatusText, StringComparison.Ordinal);

        stub.Body = "{\"decision\":\"allow\"}";
        await vm.TestDecisionAsync();
        Assert.Contains("放行", vm.TestOutput, StringComparison.Ordinal);
        Assert.Contains("决策测试命中：放行", vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WebHookViewModel_FailedCallback_ShowsHok2001AndCountsFailure()
    {
        using var dir = new TempDirectory();
        var log = new RingBufferLogSink(128, LogLevel.Debug);
        var gate = new AutomationGate();
        using var http = new HttpClient(new StubHttpHandler { Fail = true });
        using var webHook = new WebHookDispatcher(SystemClock.Instance, log, gate, new AutomationBudget(clock: SystemClock.Instance), http);
        var forwarder = new ForwarderDispatcher(SystemClock.Instance, log, gate, http);
        var service = new AutomationService(gate, webHook, forwarder, new InMemoryAutomationRuleStore(), log, Path.Combine(dir.Path, "config", "automation.json"));
        var vm = new WebHookViewModel(service);

        vm.TargetUrl = "https://example.com/hook";
        await vm.StartAsync();
        await vm.TestAsync();
        Assert.Contains("失败", vm.TestOutput, StringComparison.Ordinal);
        Assert.Contains("HOK-2001", vm.TestOutput, StringComparison.Ordinal);
        Assert.Contains("测试回调失败", vm.StatusText, StringComparison.Ordinal);

        // 启动后运行中再次启动被拒绝（按钮禁用，模型层仍给出中文原因）。
        await vm.StartAsync();
        Assert.Contains("失败", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains("已在运行", vm.StatusText, StringComparison.Ordinal);

        // 转发器启动被互斥门拒绝。
        var forwarderVm = new ForwarderViewModel(service);
        await forwarderVm.RefreshAsync();
        forwarderVm.TargetUrl = "https://example.com/fwd";
        await forwarderVm.StartAsync();
        Assert.Contains("失败", forwarderVm.StatusText, StringComparison.Ordinal);
        Assert.Contains("WebHook", forwarderVm.StatusText, StringComparison.Ordinal);
        Assert.Contains("接管", forwarderVm.StatusText, StringComparison.Ordinal);
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        public bool Fail { get; set; }

        /// <summary>响应体（默认 <c>{"ok":true}</c>；决策测试用例可改为 allow / deny）。</summary>
        public string Body { get; set; } = "{\"ok\":true}";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var response = new HttpResponseMessage(Fail ? HttpStatusCode.InternalServerError : HttpStatusCode.OK)
            {
                Content = new StringContent(Body, Encoding.UTF8, "application/json"),
            };
            return Task.FromResult(response);
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "netlens-ui-automation-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
